package flowupdate

import (
	"bytes"
	"context"
	"crypto/ed25519"
	"crypto/sha256"
	"encoding/base64"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

const (
	repo      = "Test-Org/FlowMerge"
	latest    = "1.10.2"
	installed = "1.9.8"
	api       = "https://api.github.com/repos/" + repo + "/releases/latest"
	page      = "https://github.com/" + repo + "/releases/tag/v" + latest
	base      = "https://github.com/" + repo + "/releases/download/v" + latest + "/"
	cdn       = "https://release-assets.githubusercontent.com/asset?key=temporary"
)

// Never use a network or actual publisher credentials during tests.
type fixture struct {
	t         *testing.T
	pub       string
	key       ed25519.PrivateKey
	files     map[string]string
	redirects map[string]string
	calls     []string
}

func testSource(t *testing.T) *fixture {
	t.Helper()
	pub, key, err := ed25519.GenerateKey(nil)
	if err != nil {
		t.Fatal(err)
	}
	f := &fixture{t: t, pub: base64.StdEncoding.EncodeToString(pub), key: key, files: map[string]string{}, redirects: map[string]string{}}
	file := "fixture only"
	f.files[base+binaryName] = file
	f.sign(fmt.Sprintf("{\"repo\":%q, \"version\":%q, \"size\":%d, \"sha256\":\"%x\"}\n", repo, latest, len(file), sha256.Sum256([]byte(file))))
	return f
}
func (f *fixture) sign(m string) {
	f.files[base+metadataName] = m
	f.files[base+signatureName] = base64.StdEncoding.EncodeToString(ed25519.Sign(f.key, []byte(m))) + "\n"
	assets := []map[string]any{}
	for _, name := range []string{metadataName, signatureName, binaryName} {
		assets = append(assets, map[string]any{"name": name, "state": "uploaded", "size": len(f.files[base+name]), "browser_download_url": base + name})
	}
	gh := map[string]any{"tag_name": "v" + latest, "html_url": page, "body": "  Update \u202e1\n", "draft": false, "prerelease": false, "assets": assets}
	b, err := json.Marshal(gh)
	if err != nil {
		f.t.Fatal(err)
	}
	f.files[api] = string(b)
}
func (f *fixture) RoundTrip(req *http.Request) (*http.Response, error) {
	if req.Method != "GET" || req.Header.Get("Authorization") != "" || req.Header.Get("User-Agent") == "" {
		f.t.Fatal("unexpected request")
	}
	u := req.URL.String()
	f.calls = append(f.calls, u)
	data, ok := f.files[u]
	res := &http.Response{Request: req, StatusCode: 200, Body: io.NopCloser(strings.NewReader(data)), ContentLength: -1, Header: make(http.Header)}
	if location, redirect := f.redirects[u]; redirect {
		res.StatusCode = 302
		res.Header.Set("Location", location)
	} else if !ok {
		res.StatusCode = 404
	}
	return res, nil
}
func (f *fixture) check() (Release, error) {
	return (service{f}).check(context.Background(), repo, installed, f.pub)
}

func TestSignedDownloadAndOfflineVerification(t *testing.T) {
	f := testSource(t)
	r, err := f.check()
	if err != nil || r.Version != latest || r.Repo != repo || r.Notes != "Update 1" || r.URL != page {
		t.Fatalf("release=%+v, err=%v", r, err)
	}
	if len(f.calls) != 3 || f.calls[2] != base+signatureName {
		t.Fatal(f.calls)
	}
	f.redirects[base+binaryName] = cdn
	f.files[cdn] = f.files[base+binaryName]
	dir := filepath.Join(t.TempDir(), "Updates")
	path, err := (service{f}).download(context.Background(), r, dir)
	if err != nil {
		t.Fatal(err)
	}
	if filepath.Ext(path) != ".exe" || filepath.Dir(path) != dir {
		t.Fatal(path)
	}
	second, err := (service{f}).download(context.Background(), r, dir)
	if err != nil || second == path {
		t.Fatalf("second download: %q, %v", second, err)
	}
	files, err := os.ReadDir(dir)
	if err != nil || len(files) != 2 {
		t.Fatal("temporary file remained", err)
	}
	m, sig := Signed(r)
	if string(m) != f.files[base+metadataName] || string(sig) != f.files[base+signatureName] {
		t.Fatal("saved bytes changed")
	}
	got, err := VerifySaved(repo, installed, f.pub, m, sig, path)
	if err != nil || r.Version != got.Version || r.URL != got.URL {
		t.Fatalf("offline: %+v %v", got, err)
	}
	if _, err = VerifySaved(repo, latest, f.pub, m, sig, path); err == nil {
		t.Fatal("accepted replay")
	}
	if _, err = VerifySaved("Other/FlowMerge", installed, f.pub, m, sig, path); err == nil {
		t.Fatal("accepted different repository")
	}
	if _, err = VerifySaved(repo, installed, testSource(t).pub, m, sig, path); err == nil {
		t.Fatal("accepted different publisher")
	}
	m[0] = 'X'
	sig[0] = '!'
	if _, err = VerifySaved(repo, installed, f.pub, m, sig, path); err == nil {
		t.Fatal("accepted broken signature")
	}
	m, sig = Signed(r)
	if m[0] != '{' || sig[0] == '!' {
		t.Fatal("shared manifest storage")
	}
	if err = os.WriteFile(path, bytes.Repeat([]byte{'x'}, len(f.files[cdn])), 0600); err != nil {
		t.Fatal(err)
	}
	if _, err = VerifySaved(repo, installed, f.pub, m, sig, path); !errors.Is(err, badBinary) {
		t.Fatal("accepted modified file", err)
	}
}
func TestDownloadRejectsTampering(t *testing.T) {
	f := testSource(t)
	r, err := f.check()
	if err != nil {
		t.Fatal(err)
	}
	dir := t.TempDir()
	for _, data := range []string{"", "truncated", "fixture onlyX", "fixture ONLY"} {
		f.files[base+binaryName] = data
		if path, err := (service{f}).download(context.Background(), r, dir); err == nil || path != "" {
			t.Fatal("invalid binary saved")
		}
		files, err := os.ReadDir(dir)
		if err != nil || len(files) != 0 {
			t.Fatal("invalid data persisted")
		}
	}
	original := len(f.calls)
	r.Repo = "Other/FlowMerge"
	for _, fake := range []Release{{Version: latest, Repo: repo}, r} {
		if _, err := (service{f}).download(context.Background(), fake, dir); err == nil || len(f.calls) != original {
			t.Fatal("forged release passed")
		}
	}
}
func TestRejectRedirects(t *testing.T) {
	for _, target := range []string{"https://example.org/update", "http://release-assets.githubusercontent.com/asset", "https://github.com/other", "https://release-assets.githubusercontent.com:8443/file", "https://foo@release-assets.githubusercontent.com/file", "https://release-assets.githubusercontent.com.example.org/"} {
		f := testSource(t)
		f.redirects[base+metadataName] = target
		if _, err := f.check(); !errors.Is(err, badRedirect) || len(f.calls) != 2 {
			t.Fatalf("redirect %s: %v", target, err)
		}
	}
	f := testSource(t)
	f.redirects[api] = cdn
	if _, err := f.check(); !errors.Is(err, badRedirect) {
		t.Fatal("API redirected")
	}
	f = testSource(t)
	f.redirects[base+metadataName] = cdn
	f.redirects[cdn] = cdn
	if _, err := f.check(); !errors.Is(err, badRedirect) || strings.Contains(err.Error(), "temporary") {
		t.Fatal("second redirect", err)
	}
}
func TestReleaseMetadata(t *testing.T) {
	for _, v := range []string{latest, "2.0.0", "1.11.0"} {
		f := testSource(t)
		r, err := (service{f}).check(context.Background(), repo, v, f.pub)
		if err != nil || r.Version != "" || len(f.calls) != 1 {
			t.Fatalf("downgrade %s: %+v, %v", v, r, err)
		}
	}
	for _, change := range [][2]string{
		{"false", "true"}, {"uploaded", "new"}, {"v" + latest, "v1.10.2-beta.1"}, {"v" + latest, "v01.10.2"},
		{page, "https://example.org"}, {base + binaryName, base + "other.exe"}, {base + signatureName, "unsafe"}, {base + metadataName, "missing"},
	} {
		f := testSource(t)
		f.files[api] = strings.ReplaceAll(f.files[api], change[0], change[1])
		if _, err := f.check(); err == nil || len(f.calls) != 1 {
			t.Fatal("accepted metadata", change)
		}
	}
	for _, bad := range []string{"../owner/FlowMerge", "Owner/FlowMerge?param", "Owner/FlowMerge/other", "Other/FlowMerge#x", ""} {
		f := testSource(t)
		if _, err := (service{f}).check(context.Background(), bad, installed, f.pub); err == nil || len(f.calls) != 0 {
			t.Fatal("invalid source used", bad)
		}
	}
}
func TestRejectManifestErrors(t *testing.T) {
	for _, name := range []string{metadataName, signatureName} {
		f := testSource(t)
		data := f.files[base+name]
		f.files[base+name] = "!" + data[1:]
		if _, err := f.check(); !errors.Is(err, badSignature) {
			t.Fatal("accepted changed bytes", name, err)
		}
	}
	for _, change := range [][2]string{
		{"{", "{\"repo\":\"evil/FlowMerge\","}, {"{", "{\"unknown\":true,"}, {"}", "}{}"},
		{repo, "Other/FlowMerge"}, {latest, "1.11.0"}, {latest, installed}, {latest, "1.10.2-rc1"},
		{"\"sha256\":\"", "\"sha256\":\"g"}, {"\"size\":12", "\"size\":13"}, {"\"size\":12", "\"size\":-1"},
	} {
		f := testSource(t)
		raw := strings.Replace(f.files[base+metadataName], change[0], change[1], 1)
		f.sign(raw)
		if _, err := f.check(); err == nil {
			t.Fatal("accepted manifest", change)
		}
	}
}
