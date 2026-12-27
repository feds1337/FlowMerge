package main

import (
	"bytes"
	"crypto/ed25519"
	"crypto/sha256"
	"encoding/base64"
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"testing"

	"golang.org/x/sys/windows"
)

const (
	testRepo  = "Example/FlowMerge"
	testOlder = "1.9.9"
	testNewer = "1.10.0"
)

// Each test generates an independent, in-memory publisher. The payload is
// inert text and never executed; all marker writes are inside t.TempDir().
type updateFixture struct {
	folder, key string
	priv        ed25519.PrivateKey
}

func mockPublisher(t *testing.T) updateFixture {
	t.Helper()
	pub, priv, err := ed25519.GenerateKey(nil)
	if err != nil {
		t.Fatal(err)
	}
	return updateFixture{folder: t.TempDir(), key: base64.StdEncoding.EncodeToString(pub), priv: priv}
}

func (f updateFixture) stage(t *testing.T, v string) appliedUpdate {
	t.Helper()
	name := "FlowMerge-" + v + "-ABCDEFGHIJKLMNOPQRSTUVWXYZ.exe"
	data := []byte("inert test bytes for " + v)
	if err := os.WriteFile(filepath.Join(f.folder, name), data, 0600); err != nil {
		t.Fatal(err)
	}
	raw := []byte(fmt.Sprintf("{\"repo\":%q,\"version\":%q,\"size\":%d,\"sha256\":\"%x\"}\n", testRepo, v, len(data), sha256.Sum256(data)))
	sig := base64.StdEncoding.EncodeToString(ed25519.Sign(f.priv, raw))
	return appliedUpdate{File: name, Manifest: raw, Signature: []byte(sig + "\n")}
}

func (f updateFixture) save(t *testing.T, item appliedUpdate) {
	t.Helper()
	if err := saveInstalled(f.folder, item); err != nil {
		t.Fatal(err)
	}
}

func TestInstalledVersionPolicy(t *testing.T) {
	f := mockPublisher(t)
	if r, err := installed(f.folder, testRepo, testOlder, f.key); err != nil || r != (updateResult{}) {
		t.Fatalf("no marker: %+v %v", r, err)
	}
	item := f.stage(t, testNewer)
	f.save(t, item)
	expect := updateResult{Version: testNewer, Path: filepath.Join(f.folder, item.File)}
	if r, err := installed(f.folder, testRepo, testOlder, f.key); err != nil || r != expect {
		t.Fatalf("valid marker: %+v %v", r, err)
	}
	// A copy of FlowMerge must not keep launching itself, or an older build.
	for _, v := range []string{testNewer, "1.10.1", "2.0.0"} {
		if r, err := installed(f.folder, testRepo, v, f.key); err != nil || r != (updateResult{}) {
			t.Fatalf("rollback from %q: %+v %v", v, r, err)
		}
	}
	for _, tc := range []struct{ repo, key string }{{"Another/FlowMerge", f.key}, {testRepo, mockPublisher(t).key}, {testRepo, "malformed"}} {
		if r, err := installed(f.folder, tc.repo, testOlder, tc.key); err == nil || r != (updateResult{}) {
			t.Fatalf("unexpected publisher accepted: %+v", r)
		}
	}
}

func TestSaveInstalledAtomicReplacement(t *testing.T) {
	f := mockPublisher(t)
	from, to := f.stage(t, testNewer), f.stage(t, "1.11.0")
	f.save(t, from)
	marker := filepath.Join(f.folder, "current.json")
	before, err := os.ReadFile(marker)
	if err != nil {
		t.Fatal(err)
	}

	// A reader without FILE_SHARE_DELETE prevents replacement on Windows.
	// The failed publish must leave the previous marker intact.
	path, err := windows.UTF16PtrFromString(marker)
	if err != nil {
		t.Fatal(err)
	}
	handle, err := windows.CreateFile(path, windows.GENERIC_READ, windows.FILE_SHARE_READ, nil, windows.OPEN_EXISTING, 0, 0)
	if err != nil {
		t.Fatal(err)
	}
	err = saveInstalled(f.folder, to)
	windows.CloseHandle(handle)
	if err == nil {
		t.Fatal("replaced locked marker")
	}
	if after, err := os.ReadFile(marker); err != nil || !bytes.Equal(before, after) {
		t.Fatal("old marker changed on error", err)
	}
	if r, err := installed(f.folder, testRepo, testOlder, f.key); err != nil || r.Version != testNewer {
		t.Fatal("previous release unavailable", err)
	}
	f.save(t, to)
	if r, err := installed(f.folder, testRepo, testNewer, f.key); err != nil || r.Version != "1.11.0" {
		t.Fatal("replacement failed", err)
	}
	if files, err := filepath.Glob(filepath.Join(f.folder, ".current-*.tmp")); err != nil || len(files) > 0 {
		t.Fatal("temporary marker left behind", files, err)
	}
}

func TestInstalledRejectsCorruption(t *testing.T) {
	f := mockPublisher(t)
	item := f.stage(t, testNewer)
	marker := filepath.Join(f.folder, "current.json")
	expectFailure := func(t *testing.T) {
		t.Helper()
		if r, err := installed(f.folder, testRepo, testOlder, f.key); err == nil || r != (updateResult{}) {
			t.Fatalf("accepted corrupted update: %+v", r)
		}
	}
	for _, bad := range []string{"", "{", "{}", strings.Repeat(" ", 12289)} {
		if err := os.WriteFile(marker, []byte(bad), 0600); err != nil {
			t.Fatal(err)
		}
		expectFailure(t)
	}
	broken := item
	broken.Manifest = []byte("{")
	f.save(t, broken)
	expectFailure(t)
	broken = item
	broken.Signature = f.stage(t, "2.0.0").Signature
	f.save(t, broken)
	expectFailure(t)
	broken = item
	broken.Manifest = append(bytes.Clone(item.Manifest), '\n')
	f.save(t, broken)
	expectFailure(t)
	f.save(t, item)
	exe := filepath.Join(f.folder, item.File)
	data, err := os.ReadFile(exe)
	if err != nil {
		t.Fatal(err)
	}
	data[0] ^= 1
	if err := os.WriteFile(exe, data, 0600); err != nil {
		t.Fatal(err)
	}
	expectFailure(t)
	if err := os.Remove(exe); err != nil {
		t.Fatal(err)
	}
	expectFailure(t)
	if err := os.Mkdir(exe, 0700); err != nil {
		t.Fatal(err)
	}
	expectFailure(t)
}

func TestInstalledStrictPaths(t *testing.T) {
	f := mockPublisher(t)
	item := f.stage(t, testNewer)
	name := item.File
	for _, bad := range []string{"", name + ".tmp", name + ":other", "./" + name, "..\\" + name, "a/" + name, "C:\\" + name, "\\\\localhost\\share\\" + name, name + ".", " " + name, name + "\n", "FlowMerge-1.10.0-1.exe", "FlowMerge-1.10.0-" + strings.Repeat("Z", 81) + ".exe"} {
		if validBinary.MatchString(bad) {
			t.Fatalf("invalid filename allowed: %q", bad)
		}
		item.File = bad
		f.save(t, item)
		if r, err := installed(f.folder, testRepo, testOlder, f.key); err == nil || r.Path != "" {
			t.Fatalf("invalid launch path accepted: %q", bad)
		}
	}
	// The genuine signed bytes cannot be relabelled as a different version.
	item.File = strings.Replace(name, testNewer, "2.0.0", 1)
	if err := os.Rename(filepath.Join(f.folder, name), filepath.Join(f.folder, item.File)); err != nil {
		t.Fatal(err)
	}
	f.save(t, item)
	if r, err := installed(f.folder, testRepo, testOlder, f.key); err == nil || r.Path != "" {
		t.Fatal("file and manifest versions differ")
	}
}

func TestNewerVersionStrict(t *testing.T) {
	for _, tc := range []struct {
		next, current string
		want          bool
	}{
		{"1.10.0", "1.9.9", true}, {"2.0.0", "1.99.99", true}, {"1.2.4", "1.2.3", true},
		{"1.2.3", "1.2.3", false}, {"1.2.3", "1.2.4", false}, {"1.2.9", "1.10.0", false},
	} {
		if newerVersion(tc.next, tc.current) != tc.want {
			t.Fatalf("wrong comparison %q, %q", tc.next, tc.current)
		}
	}
	for _, v := range []string{"", "v1.2.4", "1.2", "01.2.4", "1.2.4-rc.1", "1.2.4.1", "1.2.4 ", " 1.2.4", "1.2.-1", "4294967296.0.0"} {
		if newerVersion(v, "1.0.0") || newerVersion("2.0.0", v) {
			t.Fatalf("invalid version accepted: %q", v)
		}
	}
}
