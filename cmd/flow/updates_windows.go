package main

import (
	"context"
	"crypto/sha256"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"regexp"
	"strings"
	"time"

	"golang.org/x/sys/windows"
	"net-merge/internal/flowupdate"
)

// Pinned into the executable by desktop/build.ps1. Neither GitHub nor the
// installed marker can choose the public key or change the update channel.
var (
	buildVersion string
	buildRepo    string
	publisherKey string
	validBinary  = regexp.MustCompile("^FlowMerge-[0-9]+[.][0-9]+[.][0-9]+-[a-zA-Z0-9]{16,80}[.]exe$")
	validRepo    = regexp.MustCompile("^[a-zA-Z0-9]([a-zA-Z0-9-]{0,37}[a-zA-Z0-9])?/FlowMerge$")
)

type updateResult struct {
	Version, Notes, Path, Error string
}
type appliedUpdate struct {
	File                string
	Manifest, Signature []byte
}

func channel() (string, error) {
	repo := buildRepo
	// A pre-publication build on the publisher's PC learns the final repo
	// from the local release command. Distributed binaries have a fixed repo.
	if repo == "" {
		dir, err := windows.KnownFolderPath(windows.FOLDERID_LocalAppData, 0)
		if err != nil {
			return "", err
		}
		b, err := smallFile(filepath.Join(dir, "FlowMerge", "publisher.txt"), 128)
		if err == nil {
			repo = strings.TrimSpace(string(b))
		}
	}
	if !validRepo.MatchString(repo) {
		return "", errors.New("Канал GitHub появится после первой публикации FlowMerge.")
	}
	return repo, nil
}

func smallFile(p string, n int64) ([]byte, error) {
	f, err := os.Open(p)
	if err != nil {
		return nil, err
	}
	defer f.Close()
	b, err := io.ReadAll(io.LimitReader(f, n+1))
	if err != nil || int64(len(b)) > n {
		return nil, errors.New("Неверный размер файла обновления.")
	}
	return b, nil
}
func isReal(p string, folder bool) error {
	u, err := windows.UTF16PtrFromString(p)
	if err != nil {
		return err
	}
	a, err := windows.GetFileAttributes(u)
	if err != nil {
		return err
	}
	if a&windows.FILE_ATTRIBUTE_REPARSE_POINT != 0 || (a&windows.FILE_ATTRIBUTE_DIRECTORY != 0) != folder {
		return errors.New("Недопустимый путь к обновлению.")
	}
	return nil
}
func updateFolder(makeDir bool) (string, error) {
	root, err := windows.KnownFolderPath(windows.FOLDERID_ProgramFiles, 0)
	if err != nil {
		return "", err
	}
	for _, component := range []string{"FlowMerge", "Updates", fmt.Sprintf("%x", sha256.Sum256([]byte(publisherKey)))[:16]} {
		root = filepath.Join(root, component)
		if makeDir {
			if err := os.Mkdir(root, 0700); err != nil && !os.IsExist(err) {
				return "", err
			}
		}
		if err := isReal(root, true); err != nil {
			return "", err
		}
	}
	return root, nil
}

// A marker is only a pointer to untrusted bytes. Re-verify the exact signed
// version and file on every startup before returning a launch path.
func installed(folder, repo, version, key string) (updateResult, error) {
	m := filepath.Join(folder, "current.json")
	if err := isReal(m, false); err != nil {
		if os.IsNotExist(err) {
			return updateResult{}, nil
		}
		return updateResult{}, err
	}
	b, err := smallFile(m, 12288)
	if err != nil {
		return updateResult{}, err
	}
	var item appliedUpdate
	if json.Unmarshal(b, &item) != nil || !validBinary.MatchString(item.File) {
		return updateResult{}, errors.New("Повреждена запись установленного обновления.")
	}
	// Ignore the session's own version or older versions. Never use this
	// unverified comparison for authentication or for a launch decision.
	var info struct{ Version string }
	if json.Unmarshal(item.Manifest, &info) != nil || !strings.HasPrefix(item.File, "FlowMerge-"+info.Version+"-") {
		return updateResult{}, errors.New("Не удалось прочитать версию обновления.")
	}
	if !newerVersion(info.Version, version) {
		return updateResult{}, nil
	}
	p := filepath.Join(folder, item.File)
	if err := isReal(p, false); err != nil {
		return updateResult{}, err
	}
	rel, err := flowupdate.VerifySaved(repo, version, key, item.Manifest, item.Signature, p)
	if err != nil {
		return updateResult{}, err
	}
	return updateResult{Version: rel.Version, Path: p}, nil
}
func newerVersion(next, current string) bool {
	var x, y [3]uint32
	for _, v := range []struct {
		value string
		dst   *[3]uint32
	}{{next, &x}, {current, &y}} {
		if n, err := fmt.Sscanf(v.value, "%d.%d.%d", &v.dst[0], &v.dst[1], &v.dst[2]); n != 3 || err != nil {
			return false
		}
		if v.value != fmt.Sprintf("%d.%d.%d", v.dst[0], v.dst[1], v.dst[2]) {
			return false
		}
	}
	for i := range x {
		if x[i] != y[i] {
			return x[i] > y[i]
		}
	}
	return false
}
func saveInstalled(folder string, marker appliedUpdate) error {
	b, err := json.Marshal(marker)
	if err != nil {
		return err
	}
	f, err := os.CreateTemp(folder, ".current-*.tmp")
	if err != nil {
		return err
	}
	defer os.Remove(f.Name())
	if _, err = f.Write(b); err == nil {
		err = f.Sync()
	}
	if e := f.Close(); err == nil {
		err = e
	}
	if err != nil {
		return err
	}
	return os.Rename(f.Name(), filepath.Join(folder, "current.json"))
}

func updateCommand(args []string) (updateResult, error) {
	var none updateResult
	if len(args) == 1 && args[0] == "lookup" {
		folder, err := updateFolder(false)
		if os.IsNotExist(err) {
			return none, nil
		}
		if err != nil {
			return none, err
		}
		repo, err := channel()
		if err != nil {
			return none, nil
		}
		return installed(folder, repo, buildVersion, publisherKey)
	}
	if !(len(args) == 1 && args[0] == "check" || len(args) == 2 && args[0] == "install") {
		return none, errors.New("Неверная команда обновления.")
	}
	repo, err := channel()
	if err != nil {
		return none, err
	}
	ctx, cancel := context.WithTimeout(context.Background(), 215*time.Second)
	defer cancel()
	rel, err := flowupdate.Check(ctx, repo, buildVersion, publisherKey)
	if err != nil {
		return none, err
	}
	if args[0] == "check" {
		return updateResult{Version: rel.Version, Notes: rel.Notes}, nil
	}
	if rel.Version == "" || rel.Version != args[1] {
		return none, errors.New("Выпуск изменился. Снова проверьте обновления.")
	}
	if !windows.GetCurrentProcessToken().IsElevated() {
		return none, errors.New("Для установки нужны права администратора.")
	}
	folder, err := updateFolder(true)
	if err != nil {
		return none, err
	}
	existing, err := installed(folder, repo, buildVersion, publisherKey)
	if err == nil && existing.Version != "" && !newerVersion(rel.Version, existing.Version) {
		return existing, nil
	}
	p, err := flowupdate.Download(ctx, rel, folder)
	if err != nil {
		return none, err
	}
	keep := false
	defer func() {
		if !keep {
			_ = os.Remove(p)
		}
	}()
	manifest, signature := flowupdate.Signed(rel)
	item := appliedUpdate{filepath.Base(p), manifest, signature}
	if !validBinary.MatchString(item.File) {
		return none, errors.New("Неверное имя обновления.")
	}
	if _, err := flowupdate.VerifySaved(repo, buildVersion, publisherKey, manifest, signature, p); err != nil {
		return none, err
	}
	if err := saveInstalled(folder, item); err != nil {
		return none, err
	}
	keep = true
	return updateResult{Version: rel.Version, Path: p}, nil
}
