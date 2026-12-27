package flowvpn

import (
	"bytes"
	"errors"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"strings"
	"unsafe"

	"golang.org/x/sys/windows"
)

const tunnelName = "FlowPersonal"

func userPath() (string, error) {
	local, err := windows.KnownFolderPath(windows.FOLDERID_LocalAppData, 0)
	if err != nil {
		return "", err
	}
	return filepath.Join(local, "FlowMerge", "profile.bin"), nil
}

type paths struct {
	daemon, wg, config string
}

func systemPaths() (paths, error) {
	root, err := windows.KnownFolderPath(windows.FOLDERID_ProgramFiles, 0)
	if err != nil {
		return paths{}, err
	}
	return paths{filepath.Join(root, "WireGuard", "wireguard.exe"), filepath.Join(root, "WireGuard", "wg.exe"),
		filepath.Join(root, "FlowTunnelData", tunnelName+".conf.dpapi")}, nil
}

// WireGuard checks the DPAPI description against the exact tunnel name.
// Only the ACL-protected copy read by the LocalSystem service uses machine scope.
func encrypt(plain []byte, machine bool) ([]byte, error) {
	in := windows.DataBlob{Size: uint32(len(plain)), Data: unsafe.SliceData(plain)}
	var out windows.DataBlob
	flags := uint32(windows.CRYPTPROTECT_UI_FORBIDDEN)
	if machine {
		flags |= windows.CRYPTPROTECT_LOCAL_MACHINE
	}
	name, _ := windows.UTF16PtrFromString(tunnelName)
	if err := windows.CryptProtectData(&in, name, nil, 0, nil, flags, &out); err != nil {
		return nil, err
	}
	defer windows.LocalFree(windows.Handle(unsafe.Pointer(out.Data)))
	return bytes.Clone(unsafe.Slice(out.Data, out.Size)), nil
}

func decrypt(blob []byte) ([]byte, error) {
	in := windows.DataBlob{Size: uint32(len(blob)), Data: unsafe.SliceData(blob)}
	var out windows.DataBlob
	if err := windows.CryptUnprotectData(&in, nil, nil, 0, nil, windows.CRYPTPROTECT_UI_FORBIDDEN, &out); err != nil {
		return nil, fmt.Errorf("не удалось расшифровать профиль в этой учётной записи Windows: %w", err)
	}
	defer windows.LocalFree(windows.Handle(unsafe.Pointer(out.Data)))
	data := unsafe.Slice(out.Data, out.Size)
	defer clear(data)
	return bytes.Clone(data), nil
}

func checkPath(path string, dir bool) error {
	ptr, err := windows.UTF16PtrFromString(path)
	if err != nil {
		return err
	}
	attrs, err := windows.GetFileAttributes(ptr)
	if err != nil {
		return err
	}
	if attrs&windows.FILE_ATTRIBUTE_REPARSE_POINT != 0 || (attrs&windows.FILE_ATTRIBUTE_DIRECTORY != 0) != dir {
		return errors.New("небезопасный путь к файлам WireGuard")
	}
	return nil
}

// The parent of dir is the system's Program Files directory. No network
// profile or user-supplied path ever determines the location of this file.
func privateDir(dir string) error {
	sd, err := windows.SecurityDescriptorFromString("D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)")
	if err != nil {
		return err
	}
	sa := windows.SecurityAttributes{Length: uint32(unsafe.Sizeof(windows.SecurityAttributes{})), SecurityDescriptor: sd}
	p, err := windows.UTF16PtrFromString(dir)
	if err != nil {
		return err
	}
	err = windows.CreateDirectory(p, &sa)
	if err != nil && !errors.Is(err, windows.ERROR_ALREADY_EXISTS) {
		return err
	}
	if err := checkPath(dir, true); err != nil {
		return err
	}
	// Never change permissions of an unrelated directory. Require the exact
	// inheritable, protected ACL, including on file systems that ignore ACLs.
	stored, err := windows.GetNamedSecurityInfo(dir, windows.SE_FILE_OBJECT, windows.DACL_SECURITY_INFORMATION)
	if err != nil {
		return err
	}
	want := sd.String()
	// Windows may set the auto-inherited bookkeeping bit even when the
	// protected DACL inherits no ACEs.
	got := strings.Replace(stored.String(), "D:PAI(", "D:P(", 1)
	if want == "" || got != want {
		return errors.New("каталог FlowTunnelData должен быть доступен только SYSTEM и администраторам")
	}
	return nil
}

// A temporary file in the same folder inherits its ACL. Only encrypted
// contents are ever written, and a failed write preserves the previous file.
func atomicWrite(path string, sealed []byte) error {
	if err := checkPath(path, false); err != nil && !os.IsNotExist(err) {
		return err
	}
	f, err := os.CreateTemp(filepath.Dir(path), ".flow-*.tmp")
	if err != nil {
		return err
	}
	defer os.Remove(f.Name())
	_, err = f.Write(sealed)
	if err == nil {
		err = f.Sync()
	}
	if closeErr := f.Close(); err == nil {
		err = closeErr
	}
	if err != nil {
		return err
	}
	return os.Rename(f.Name(), path)
}

// Save validates a single dual-stack WireGuard peer and encrypts the imported
// profile for the current user. The caller owns and should clear data.
func Save(data []byte) error {
	path, err := userPath()
	if err != nil {
		return err
	}
	return saveAt(path, data)
}

func saveAt(path string, data []byte) error {
	plain, _, err := canonical(data)
	if err != nil {
		return err
	}
	defer clear(plain)
	sealed, err := encrypt(plain, false)
	if err != nil {
		return err
	}
	if err := os.Mkdir(filepath.Dir(path), 0700); err != nil && !os.IsExist(err) {
		return err
	}
	if err := checkPath(filepath.Dir(path), true); err != nil {
		return err
	}
	return atomicWrite(path, sealed)
}

func loadAt(path string) ([]byte, string, error) {
	if err := checkPath(filepath.Dir(path), true); err != nil {
		return nil, "", err
	}
	if err := checkPath(path, false); err != nil {
		return nil, "", err
	}
	f, err := os.Open(path)
	if err != nil {
		return nil, "", err
	}
	defer f.Close()
	sealed, err := io.ReadAll(io.LimitReader(f, 2*maxProfile+1))
	if err != nil {
		return nil, "", err
	}
	if len(sealed) == 0 || len(sealed) > 2*maxProfile {
		return nil, "", errors.New("файл профиля повреждён")
	}
	plain, err := decrypt(sealed)
	if err != nil {
		return nil, "", err
	}
	defer clear(plain)
	return canonical(plain)
}

func load() ([]byte, string, error) {
	path, err := userPath()
	if err != nil {
		return nil, "", err
	}
	data, endpoint, err := loadAt(path)
	if os.IsNotExist(err) {
		return nil, "", errors.New("импортируйте профиль WireGuard")
	}
	return data, endpoint, err
}

// ProfileInfo deliberately exposes just the configured endpoint.
func ProfileInfo() (string, error) {
	data, endpoint, err := load()
	clear(data)
	return endpoint, err
}

func removeConfig(path string) error {
	if err := checkPath(filepath.Dir(path), true); err != nil {
		if os.IsNotExist(err) {
			return nil
		}
		return err
	}
	if err := checkPath(path, false); err != nil {
		if os.IsNotExist(err) {
			return nil
		}
		return err
	}
	if err := os.Remove(path); err != nil && !os.IsNotExist(err) {
		return err
	}
	return nil
}
