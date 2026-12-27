// Command flow-sign is the publisher's local, offline release signer.
// Only the base64 verification key is needed by the Windows dashboard.
package main

import (
	"crypto/ed25519"
	"crypto/rand"
	"crypto/sha256"
	"encoding/base64"
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"regexp"
	"strings"
	"unsafe"

	"golang.org/x/sys/windows"
)

const (
	keyFile    = "release.key.dpapi"
	purpose    = "FlowMerge Ed25519 release signing seed v1"
	binaryName = "FlowMerge.exe"
)

func main() {
	local, err := windows.KnownFolderPath(windows.FOLDERID_LocalAppData, 0)
	if err == nil {
		err = run(os.Args[1:], filepath.Join(local, "FlowMergePublisher"), os.Stdout)
	}
	if err != nil {
		fmt.Fprintln(os.Stderr, "flow-sign:", err)
		os.Exit(1)
	}
}

func run(args []string, keyDir string, out io.Writer) error {
	usage := errors.New("flow-sign init | public | sign -repo OWNER/FlowMerge -version X.Y.Z -dir dist")
	if len(args) == 0 {
		return usage
	}
	switch args[0] {
	case "init", "public":
		if len(args) != 1 {
			return usage
		}
		k, err := loadKey(keyDir, args[0] == "init")
		if err != nil {
			return err
		}
		defer clear(k)
		_, err = fmt.Fprintln(out, base64.StdEncoding.EncodeToString(k.Public().(ed25519.PublicKey)))
		return err
	case "sign":
		fs := flag.NewFlagSet("sign", flag.ContinueOnError)
		fs.SetOutput(io.Discard)
		repo := fs.String("repo", "", "release repository")
		version := fs.String("version", "", "release version")
		dir := fs.String("dir", "dist", "folder with FlowMerge.exe")
		if err := fs.Parse(args[1:]); err != nil || fs.NArg() != 0 || *dir == "" ||
			!ownerRepo.MatchString(*repo) || strings.Contains(*repo, "--") || !stable.MatchString(*version) {
			return usage
		}
		k, err := loadKey(keyDir, false)
		if err != nil {
			return err
		}
		defer clear(k)
		return sign(k, *repo, *version, *dir)
	default:
		return usage
	}
}

var (
	ownerRepo = regexp.MustCompile("^[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,37}[a-zA-Z0-9])?/FlowMerge$")
	stable    = regexp.MustCompile("^(0|[1-9][0-9]{0,4})[.](0|[1-9][0-9]{0,4})[.](0|[1-9][0-9]{0,4})$")
)

type manifest struct {
	Version string `json:"version"`
	Repo    string `json:"repo"`
	SHA256  string `json:"sha256"`
	Size    int64  `json:"size"`
}

func sign(k ed25519.PrivateKey, repo, version, dir string) error {
	folder, err := openChecked(dir, true)
	if err != nil {
		return err
	}
	defer folder.Close()
	f, err := openChecked(filepath.Join(dir, binaryName), false)
	if err != nil {
		return err
	}
	defer f.Close()
	h := sha256.New()
	size, err := io.Copy(h, f)
	if err != nil {
		return err
	}
	if size == 0 {
		return errors.New("empty executable")
	}
	sum := fmt.Sprintf("%x", h.Sum(nil))
	b, err := json.Marshal(manifest{Version: version, Repo: repo, SHA256: sum, Size: size})
	if err != nil {
		return err
	}
	sig := base64.StdEncoding.EncodeToString(ed25519.Sign(k, b))
	parts := []struct {
		name string
		data []byte
	}{
		{"flowmerge.json", b},
		{"flowmerge.sig", []byte(sig)},
		{"SHA256SUMS.txt", []byte(sum + "  " + binaryName + "\n")},
	}
	for _, p := range parts {
		path := filepath.Join(dir, p.name)
		file, err := openChecked(path, false)
		if err == nil {
			file.Close()
		} else if !os.IsNotExist(err) {
			return err
		}
	}
	for _, p := range parts {
		if err := store(filepath.Join(dir, p.name), p.data, true); err != nil {
			return err
		}
	}
	return nil
}

// Open reparse points themselves, inspect the handle before use and keep
// a non-delete-sharing handle on the directory through the whole operation.
func openChecked(path string, dir bool) (*os.File, error) {
	p, err := windows.UTF16PtrFromString(path)
	if err != nil {
		return nil, err
	}
	share := uint32(windows.FILE_SHARE_READ)
	if dir {
		share |= windows.FILE_SHARE_WRITE
	}
	h, err := windows.CreateFile(p, windows.GENERIC_READ, share, nil, windows.OPEN_EXISTING,
		windows.FILE_FLAG_BACKUP_SEMANTICS|windows.FILE_FLAG_OPEN_REPARSE_POINT, 0)
	if err != nil {
		return nil, &os.PathError{Op: "open", Path: path, Err: err}
	}
	var info windows.ByHandleFileInformation
	err = windows.GetFileInformationByHandle(h, &info)
	if err == nil && (info.FileAttributes&windows.FILE_ATTRIBUTE_REPARSE_POINT != 0 ||
		(info.FileAttributes&windows.FILE_ATTRIBUTE_DIRECTORY != 0) != dir) {
		err = errors.New("expected a regular file or directory without reparse points")
	}
	if err != nil {
		windows.CloseHandle(h)
		return nil, err
	}
	return os.NewFile(uintptr(h), path), nil
}

func loadKey(dir string, init bool) (ed25519.PrivateKey, error) {
	if init {
		if err := os.Mkdir(dir, 0700); err != nil && !os.IsExist(err) {
			return nil, err
		}
	}
	d, err := openChecked(dir, true)
	if err != nil {
		return nil, err
	}
	defer d.Close()
	path := filepath.Join(dir, keyFile)
	f, err := openChecked(path, false)
	if init && os.IsNotExist(err) {
		if err := generate(path); err != nil && !os.IsExist(err) {
			return nil, err
		}
		// A concurrent initializer may have won the atomic rename. Always
		// use the key that was actually stored, including on the first run.
		f, err = openChecked(path, false)
	}
	if err != nil {
		return nil, err
	}
	defer f.Close()
	blob, err := io.ReadAll(io.LimitReader(f, 65537))
	if err != nil {
		return nil, err
	}
	if len(blob) == 0 || len(blob) > 65536 {
		return nil, errors.New("invalid signing key file")
	}
	var seed windows.DataBlob
	var name *uint16
	in := windows.DataBlob{Size: uint32(len(blob)), Data: &blob[0]}
	if err := windows.CryptUnprotectData(&in, &name, nil, 0, nil, windows.CRYPTPROTECT_UI_FORBIDDEN, &seed); err != nil {
		return nil, err
	}
	defer windows.LocalFree(windows.Handle(unsafe.Pointer(seed.Data)))
	defer windows.LocalFree(windows.Handle(unsafe.Pointer(name)))
	raw := unsafe.Slice(seed.Data, seed.Size)
	defer clear(raw)
	if len(raw) != ed25519.SeedSize || name == nil || windows.UTF16PtrToString(name) != purpose {
		return nil, errors.New("unexpected DPAPI signing key type")
	}
	return ed25519.NewKeyFromSeed(raw), nil
}

func generate(path string) error {
	_, priv, err := ed25519.GenerateKey(rand.Reader)
	if err != nil {
		return err
	}
	defer clear(priv)
	seed := priv.Seed()
	defer clear(seed)
	in := windows.DataBlob{Size: uint32(len(seed)), Data: &seed[0]}
	var out windows.DataBlob
	name, _ := windows.UTF16PtrFromString(purpose)
	// Omitting CRYPTPROTECT_LOCAL_MACHINE binds this to the current user.
	if err := windows.CryptProtectData(&in, name, nil, 0, nil, windows.CRYPTPROTECT_UI_FORBIDDEN, &out); err != nil {
		return err
	}
	defer windows.LocalFree(windows.Handle(unsafe.Pointer(out.Data)))
	return store(path, unsafe.Slice(out.Data, out.Size), false)
}

// Write a complete file first, then publish the name in one rename.
// MOVEFILE_REPLACE_EXISTING is strictly reserved for public release metadata.
func store(path string, data []byte, replace bool) error {
	f, err := os.CreateTemp(filepath.Dir(path), ".flow-sign-*.tmp")
	if err != nil {
		return err
	}
	defer os.Remove(f.Name())
	_, err = f.Write(data)
	if err == nil {
		err = f.Sync()
	}
	if e := f.Close(); err == nil {
		err = e
	}
	if err != nil {
		return err
	}
	src, err := windows.UTF16PtrFromString(f.Name())
	if err != nil {
		return err
	}
	dst, err := windows.UTF16PtrFromString(path)
	if err != nil {
		return err
	}
	flags := uint32(windows.MOVEFILE_WRITE_THROUGH)
	if replace {
		flags |= windows.MOVEFILE_REPLACE_EXISTING
	}
	return windows.MoveFileEx(src, dst, flags)
}
