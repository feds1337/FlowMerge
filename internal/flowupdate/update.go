// Package flowupdate checks public GitHub releases against a pinned Ed25519
// publisher key. It never runs an executable or changes the running installation.
package flowupdate

import (
	"bytes"
	"context"
	"crypto/ed25519"
	"crypto/rand"
	"crypto/sha256"
	"encoding/base64"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"regexp"
	"slices"
	"strconv"
	"strings"
	"time"
	"unicode"
)

const (
	maxBinary     = 128 << 20
	metadataName  = "flowmerge.json"
	signatureName = "flowmerge.sig"
	binaryName    = "FlowMerge.exe"
)

// A Release with an empty Version indicates the installed build is current.
// Notes are GitHub's release description. Only display them as plain text.
// Keep the value returned by Check intact until Download finishes.
type Release struct {
	Version string
	Notes   string
	URL     string
	Repo    string
	signed  *manifest
}

type manifest struct {
	Version        string
	Repo           string
	SHA256         string
	Size           int64
	raw, signature []byte
}

var (
	repository   = regexp.MustCompile("^[a-zA-Z0-9]([a-zA-Z0-9-]{0,37}[a-zA-Z0-9])?/FlowMerge$")
	stable       = regexp.MustCompile("^(0|[1-9][0-9]{0,8})([.](0|[1-9][0-9]{0,8})){2}$")
	digest       = regexp.MustCompile("^[a-f0-9]{64}$")
	badMetadata  = errors.New("GitHub вернул некорректные данные выпуска FlowMerge.")
	badSignature = errors.New("Не удалось подтвердить подпись обновления FlowMerge.")
	badManifest  = errors.New("Манифест обновления не соответствует выпуску FlowMerge.")
	badBinary    = errors.New("Размер или контрольная сумма файла не совпадают с подписанным манифестом.")
	badRedirect  = errors.New("Небезопасное перенаправление при проверке обновлений.")
)

func parseVersion(v string) ([3]int, bool) {
	var n [3]int
	if !stable.MatchString(v) {
		return n, false
	}
	for i, s := range strings.Split(v, ".") {
		n[i], _ = strconv.Atoi(s)
	}
	return n, true
}

func releasePath(repo, version string) string {
	return "https://github.com/" + repo + "/releases/download/v" + version + "/"
}

// The API must never redirect to a different repository. A download may
// redirect only once, from github.com to a GitHub-operated release CDN.
func follow(req *http.Request, via []*http.Request) error {
	u := req.URL
	if len(via) != 1 || via[0].URL.Host != "github.com" || u.Scheme != "https" || u.User != nil || u.Fragment != "" {
		return badRedirect
	}
	switch u.Host {
	case "release-assets.githubusercontent.com", "objects.githubusercontent.com", "github-releases.githubusercontent.com":
		req.Header.Del("Referer")
		return nil
	}
	return badRedirect
}

type service struct{ transport http.RoundTripper }

func (s service) open(ctx context.Context, url string, limit int64) (io.ReadCloser, error) {
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, url, nil)
	if err != nil {
		return nil, badMetadata
	}
	req.Header.Set("User-Agent", "FlowMerge-Updater")
	if req.URL.Host == "api.github.com" {
		req.Header.Set("Accept", "application/vnd.github+json")
	} else {
		req.Header.Set("Accept", "application/octet-stream")
	}
	client := http.Client{Transport: s.transport, CheckRedirect: follow}
	res, err := client.Do(req)
	if err != nil {
		if errors.Is(err, badRedirect) {
			return nil, badRedirect
		}
		// Redirect targets can contain temporary CDN credentials.
		return nil, errors.New("Не удалось подключиться к GitHub. Проверьте интернет и повторите попытку.")
	}
	if res.StatusCode != http.StatusOK {
		res.Body.Close()
		if res.StatusCode == http.StatusNotFound {
			return nil, errors.New("Выпуск или файл обновления пока недоступен на GitHub.")
		}
		return nil, fmt.Errorf("GitHub не выдал обновление (HTTP %d).", res.StatusCode)
	}
	if res.ContentLength > limit {
		res.Body.Close()
		return nil, errors.New("Размер файла обновления превышает допустимый предел.")
	}
	return res.Body, nil
}

func (s service) read(ctx context.Context, url string, limit int64) ([]byte, error) {
	stream, err := s.open(ctx, url, limit)
	if err != nil {
		return nil, err
	}
	defer stream.Close()
	data, err := io.ReadAll(io.LimitReader(stream, limit+1))
	if err != nil || int64(len(data)) > limit || len(data) == 0 {
		return nil, errors.New("Не удалось прочитать сведения об обновлении.")
	}
	return data, nil
}

func releaseNotes(body string) string {
	var b strings.Builder
	for _, c := range strings.TrimSpace(body) {
		if c != '\n' && c != '\t' && (unicode.IsControl(c) || unicode.Is(unicode.Cf, c)) {
			continue
		}
		if b.Len() >= 4096 {
			b.WriteRune('…')
			break
		}
		b.WriteRune(c)
	}
	return b.String()
}

// Check uses the newest stable GitHub release. Metadata alone never grants
// permission to download a binary. The exact manifest bytes must be signed.
func Check(ctx context.Context, repo, current, publicKey string) (Release, error) {
	return (service{}).check(ctx, repo, current, publicKey)
}

type publisher struct {
	repo      string
	key       ed25519.PublicKey
	installed [3]int
}

func pinned(repo, current, publicKey string) (publisher, error) {
	pub, err := base64.StdEncoding.Strict().DecodeString(publicKey)
	installed, ok := parseVersion(current)
	if !ok || err != nil || len(pub) != ed25519.PublicKeySize || !repository.MatchString(repo) {
		return publisher{}, errors.New("У этой сборки неверно настроен источник обновлений.")
	}
	return publisher{repo: repo, key: pub, installed: installed}, nil
}

func (s service) check(ctx context.Context, repo, current, publicKey string) (Release, error) {
	ctx, cancel := context.WithTimeout(ctx, 25*time.Second)
	defer cancel()
	p, err := pinned(repo, current, publicKey)
	if err != nil {
		return Release{}, err
	}
	data, err := s.read(ctx, "https://api.github.com/repos/"+repo+"/releases/latest", 1<<20)
	if err != nil {
		return Release{}, err
	}
	var gh struct {
		Tag               string `json:"tag_name"`
		Page              string `json:"html_url"`
		Draft, Prerelease *bool
		Body              string
		Assets            []struct {
			Name, State string
			Size        int64
			URL         string `json:"browser_download_url"`
		}
	}
	if json.Unmarshal(data, &gh) != nil || gh.Draft == nil || *gh.Draft || gh.Prerelease == nil || *gh.Prerelease || !strings.HasPrefix(gh.Tag, "v") {
		return Release{}, badMetadata
	}
	version := strings.TrimPrefix(gh.Tag, "v")
	candidate, ok := parseVersion(version)
	page := "https://github.com/" + repo + "/releases/tag/" + gh.Tag
	if !ok || gh.Page != page {
		return Release{}, badMetadata
	}
	if slices.Compare(candidate[:], p.installed[:]) <= 0 {
		return Release{}, nil
	}

	// Build trusted URLs locally. Reject renamed, missing or ambiguous assets,
	// and never follow URLs from user-authored release notes.
	base := releasePath(repo, version)
	sizes := make(map[string]int64)
	for _, asset := range gh.Assets {
		switch asset.Name {
		case binaryName, metadataName, signatureName:
			if sizes[asset.Name] != 0 || asset.State != "uploaded" || asset.Size <= 0 || asset.URL != base+asset.Name {
				return Release{}, badMetadata
			}
			sizes[asset.Name] = asset.Size
		}
	}
	if len(sizes) != 3 || sizes[binaryName] > maxBinary || sizes[metadataName] > 4096 || sizes[signatureName] > 256 {
		return Release{}, badMetadata
	}
	signed, err := s.read(ctx, base+metadataName, sizes[metadataName])
	if err != nil {
		return Release{}, err
	}
	envelope, err := s.read(ctx, base+signatureName, sizes[signatureName])
	if err != nil {
		return Release{}, err
	}
	if int64(len(envelope)) != sizes[signatureName] || int64(len(signed)) != sizes[metadataName] {
		return Release{}, badMetadata
	}
	r, err := p.verify(signed, envelope)
	if err != nil {
		return Release{}, err
	}
	if r.Version != version || r.signed.Size != sizes[binaryName] {
		return Release{}, badManifest
	}
	r.Notes = releaseNotes(gh.Body)
	return r, nil
}

func (p publisher) verify(signed, envelope []byte) (Release, error) {
	if len(signed) > 4096 || len(envelope) > 256 {
		return Release{}, badManifest
	}
	sig, err := base64.StdEncoding.Strict().DecodeString(strings.TrimSpace(string(envelope)))
	if err != nil || !ed25519.Verify(p.key, signed, sig) {
		return Release{}, badSignature
	}
	m, err := parseManifest(signed)
	candidate, ok := parseVersion(m.Version)
	if err != nil || m.Repo != p.repo || !ok || slices.Compare(candidate[:], p.installed[:]) <= 0 || m.Size <= 0 || m.Size > maxBinary || !digest.MatchString(m.SHA256) {
		return Release{}, badManifest
	}
	m.raw, m.signature = bytes.Clone(signed), bytes.Clone(envelope)
	page := "https://github.com/" + m.Repo + "/releases/tag/v" + m.Version
	return Release{Version: m.Version, URL: page, Repo: m.Repo, signed: &m}, nil
}

// Signed returns independent copies of the manifest and base64 signature.
func Signed(r Release) (manifest, signature []byte) {
	if r.signed == nil || r.Repo != r.signed.Repo || r.Version != r.signed.Version {
		return nil, nil
	}
	return bytes.Clone(r.signed.raw), bytes.Clone(r.signed.signature)
}

// VerifySaved repeats publisher, anti-downgrade and file validation offline.
// The caller must keep exePath inside its own protected update directory.
func VerifySaved(repo, current, publicKey string, manifest, signature []byte, exePath string) (Release, error) {
	p, err := pinned(repo, current, publicKey)
	if err != nil {
		return Release{}, err
	}
	r, err := p.verify(manifest, signature)
	if err != nil {
		return Release{}, err
	}
	m := r.signed
	info, err := os.Lstat(exePath)
	if err != nil || !info.Mode().IsRegular() || info.Size() != m.Size {
		return Release{}, badBinary
	}
	f, err := os.Open(exePath)
	if err != nil {
		return Release{}, badBinary
	}
	defer f.Close()
	opened, err := f.Stat()
	if err != nil || !os.SameFile(info, opened) {
		return Release{}, badBinary
	}
	hash := sha256.New()
	n, err := io.Copy(hash, io.LimitReader(f, m.Size+1))
	if err != nil || n != m.Size || hex.EncodeToString(hash.Sum(nil)) != m.SHA256 {
		return Release{}, badBinary
	}
	return r, nil
}

// The signed format has exactly four distinct, case-sensitive fields.
func parseManifest(raw []byte) (manifest, error) {
	d := json.NewDecoder(bytes.NewReader(raw))
	var m manifest
	fields := map[string]any{"version": &m.Version, "repo": &m.Repo, "sha256": &m.SHA256, "size": &m.Size}
	if tok, err := d.Token(); err != nil || tok != json.Delim('{') {
		return m, badManifest
	}
	for d.More() {
		tok, err := d.Token()
		key, ok := tok.(string)
		if err != nil || !ok || fields[key] == nil || d.Decode(fields[key]) != nil {
			return m, badManifest
		}
		delete(fields, key)
	}
	if tok, err := d.Token(); err != nil || tok != json.Delim('}') || len(fields) != 0 {
		return m, badManifest
	}
	if _, err := d.Token(); err != io.EOF {
		return m, badManifest
	}
	return m, nil
}

// Download requires a trusted, access-controlled destination directory.
// The file only gets its .exe name after streaming size and digest checks.
// Nothing already present in destDir is replaced.
func Download(ctx context.Context, r Release, destDir string) (string, error) {
	return (service{}).download(ctx, r, destDir)
}

func (s service) download(ctx context.Context, r Release, destDir string) (string, error) {
	m := r.signed
	if m == nil || r.Repo != m.Repo || r.Version != m.Version {
		return "", badManifest
	}
	if !filepath.IsAbs(destDir) {
		return "", errors.New("Нужен полный путь к папке обновлений.")
	}
	ctx, cancel := context.WithTimeout(ctx, 3*time.Minute)
	defer cancel()
	body, err := s.open(ctx, releasePath(m.Repo, m.Version)+binaryName, m.Size)
	if err != nil {
		return "", err
	}
	defer body.Close()
	if err = os.MkdirAll(destDir, 0700); err != nil {
		return "", fmt.Errorf("Не удалось создать папку обновлений: %w", err)
	}
	info, err := os.Lstat(destDir)
	if err != nil || !info.IsDir() || info.Mode()&os.ModeSymlink != 0 {
		return "", errors.New("Недопустимая папка обновлений.")
	}
	root, err := os.OpenRoot(destDir)
	if err != nil {
		return "", fmt.Errorf("Не удалось открыть папку обновлений: %w", err)
	}
	defer root.Close()
	name := "FlowMerge-" + m.Version + "-" + rand.Text()
	part := name + ".part"
	final := name + ".exe"
	out, err := root.OpenFile(part, os.O_CREATE|os.O_WRONLY|os.O_EXCL, 0600)
	if err != nil {
		return "", fmt.Errorf("Не удалось создать временный файл: %w", err)
	}
	defer root.Remove(part)
	hash := sha256.New()
	size, copyErr := io.Copy(io.MultiWriter(out, hash), io.LimitReader(body, m.Size+1))
	if copyErr == nil {
		copyErr = out.Sync()
	}
	if closeErr := out.Close(); copyErr != nil || closeErr != nil || ctx.Err() != nil {
		return "", errors.New("Загрузка обновления прервалась. Попробуйте ещё раз.")
	}
	if size != m.Size || hex.EncodeToString(hash.Sum(nil)) != m.SHA256 {
		return "", badBinary
	}
	// Link is atomic and cannot overwrite an existing file (unlike Rename).
	if err = root.Link(part, final); err != nil {
		return "", fmt.Errorf("Не удалось сохранить обновление: %w", err)
	}
	return filepath.Join(destDir, final), nil
}
