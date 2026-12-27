package flowvpn

import (
	"bytes"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"unsafe"

	"golang.org/x/sys/windows"
	"golang.org/x/sys/windows/svc"
	"golang.org/x/sys/windows/svc/mgr"
)

func TestUserProfileRoundtrip(t *testing.T) {
	path := filepath.Join(t.TempDir(), "FlowMerge", "profile.bin")
	data := []byte(fixture())
	if err := saveAt(path, data); err != nil {
		t.Fatal(err)
	}
	sealed, err := os.ReadFile(path)
	if err != nil {
		t.Fatal(err)
	}
	if bytes.Contains(sealed, []byte(fixtureKey(17))) {
		t.Fatal("plaintext profile")
	}
	if err = saveAt(path, []byte("invalid")); err == nil {
		t.Fatal("invalid import succeeded")
	}
	got, ep, err := loadAt(path)
	if err != nil || !bytes.Equal(got, data) || ep != "192.0.2.16:51820" {
		t.Fatalf("profile round trip failed: %v", err)
	}
	data = bytes.Replace(data, []byte("192.0.2.16"), []byte("192.0.2.49"), 1)
	if err = saveAt(path, data); err != nil {
		t.Fatal(err)
	}
	_, ep, err = loadAt(path)
	if err != nil || ep != "192.0.2.49:51820" {
		t.Fatalf("profile replacement failed: %v", err)
	}
	if err = os.WriteFile(path, []byte("invalid"), 0600); err != nil {
		t.Fatal(err)
	}
	if _, _, err = loadAt(path); err == nil {
		t.Fatal("accepted invalid DPAPI blob")
	}
	for range 2 {
		if err = removeConfig(path); err != nil {
			t.Fatal(err)
		}
	}
}

// .NET ProtectedData.Protect(CurrentUser, null entropy) need not supply
// a DPAPI description. WireGuard's own service copy must supply one.
func TestDPAPIFormats(t *testing.T) {
	plain := []byte(fixture())
	input := windows.DataBlob{Size: uint32(len(plain)), Data: &plain[0]}
	var out windows.DataBlob
	err := windows.CryptProtectData(&input, nil, nil, 0, nil, windows.CRYPTPROTECT_UI_FORBIDDEN, &out)
	if err != nil {
		t.Fatal(err)
	}
	defer windows.LocalFree(windows.Handle(unsafe.Pointer(out.Data)))
	got, err := decrypt(unsafe.Slice(out.Data, out.Size))
	if err != nil || !bytes.Equal(got, plain) {
		t.Fatalf("import failed: %v", err)
	}

	sealed, err := encrypt(plain, true)
	if err != nil {
		t.Fatal(err)
	}
	machine := windows.DataBlob{Size: uint32(len(sealed)), Data: &sealed[0]}
	var desc *uint16
	var decoded windows.DataBlob
	err = windows.CryptUnprotectData(&machine, &desc, nil, 0, nil, windows.CRYPTPROTECT_UI_FORBIDDEN, &decoded)
	if err != nil {
		t.Fatal(err)
	}
	defer windows.LocalFree(windows.Handle(unsafe.Pointer(decoded.Data)))
	defer windows.LocalFree(windows.Handle(unsafe.Pointer(desc)))
	if windows.UTF16PtrToString(desc) != tunnelName || !bytes.Equal(unsafe.Slice(decoded.Data, decoded.Size), plain) {
		t.Fatal("wrong tunnel description or data")
	}
}

func TestServiceCollision(t *testing.T) {
	p := paths{daemon: "C:\\Program Files\\WireGuard\\wireguard.exe", config: "C:\\Program Files\\FlowTunnelData\\FlowPersonal.conf.dpapi"}
	ok := mgr.Config{ServiceType: windows.SERVICE_WIN32_OWN_PROCESS, StartType: mgr.StartManual,
		BinaryPathName: windows.ComposeCommandLine([]string{p.daemon, "/tunnelservice", p.config})}
	if !ownedByFlow(ok, p) {
		t.Fatal("own service not recognized")
	}
	for _, cmd := range []string{
		strings.Replace(ok.BinaryPathName, "FlowTunnelData", "Other", 1),
		strings.Replace(ok.BinaryPathName, "wireguard.exe", "other.exe", 1),
		strings.Replace(ok.BinaryPathName, "/tunnelservice", "/installtunnelservice", 1),
		ok.BinaryPathName + " extra", "",
	} {
		c := ok
		c.BinaryPathName = cmd
		if ownedByFlow(c, p) {
			t.Errorf("accepted foreign command %q", cmd)
		}
	}
	ok.StartType = mgr.StartAutomatic
	if ownedByFlow(ok, p) {
		t.Fatal("accepted a differently managed service")
	}
}

func TestMachineFolderACL(t *testing.T) {
	root := t.TempDir()
	dir := filepath.Join(root, "protected")
	// Restore ordinary access for test cleanup even without elevation.
	t.Cleanup(func() {
		_ = windows.SetNamedSecurityInfo(dir, windows.SE_FILE_OBJECT, windows.DACL_SECURITY_INFORMATION|windows.UNPROTECTED_DACL_SECURITY_INFORMATION, nil, nil, nil, nil)
	})
	for range 2 {
		if err := privateDir(dir); err != nil {
			t.Fatal(err)
		}
	}
	if err := privateDir(root); err == nil {
		t.Fatal("accepted a folder with a foreign ACL")
	}
}

func TestHandshakeParsing(t *testing.T) {
	peer := fixtureKey(42) + "\t"
	for _, ts := range []string{"0", "1750000000"} {
		got, err := parseHandshake([]byte(peer + ts + "\r\n"))
		if err != nil || ts == "0" && got != 0 || ts != "0" && got != 1750000000 {
			t.Fatalf("unexpected handshake: %d %v", got, err)
		}
	}
	for _, bad := range []string{"", peer + "-1", peer + "abc", "not-a-key\t1", peer + "1\n" + peer + "2"} {
		if _, err := parseHandshake([]byte(bad)); err == nil {
			t.Fatal("accepted invalid report")
		}
	}
}

// Opt-in local smoke check queries metadata only, never changes routes
// or service state and never reads the user's VPN profile.
func TestInstalledReadOnly(t *testing.T) {
	if os.Getenv("FLOWVPN_READONLY_SMOKE") != "1" {
		t.Skip("requires installed WireGuard for Windows")
	}
	p, err := systemPaths()
	if err != nil {
		t.Fatal(err)
	}
	for _, exe := range []string{p.daemon, p.wg} {
		if err := verifyBinary(exe); err != nil {
			t.Fatal(err)
		}
	}
	if _, err = IsActive(); err != nil {
		t.Fatal(err)
	}
	if _, err = OtherActive(); err != nil {
		t.Fatal(err)
	}
}

func BenchmarkOtherActive(b *testing.B) {
	b.ReportAllocs()
	for b.Loop() {
		if _, err := OtherActive(); err != nil {
			b.Fatal(err)
		}
	}
}

// Exercise all service state transitions against a fake SCM. This test
// never requests elevation, starts a real tunnel or touches the network.
type fakeService struct {
	states                 []svc.State
	startErr, queryErr     error
	starts, stops, deletes int
}

func (f *fakeService) Start(...string) error { f.starts++; return f.startErr }
func (f *fakeService) Delete() error         { f.deletes++; return nil }
func (f *fakeService) Control(cmd svc.Cmd) (svc.Status, error) {
	if cmd != svc.Stop {
		return svc.Status{}, windows.ERROR_INVALID_SERVICE_CONTROL
	}
	f.stops++
	return svc.Status{State: svc.StopPending}, nil
}
func (f *fakeService) Query() (svc.Status, error) {
	if f.queryErr != nil {
		return svc.Status{}, f.queryErr
	}
	if len(f.states) == 0 {
		return svc.Status{}, windows.ERROR_SERVICE_DOES_NOT_EXIST
	}
	current := f.states[0]
	f.states = f.states[1:]
	return svc.Status{State: current, Accepts: svc.AcceptStop}, nil
}

func TestServiceLifecycle(t *testing.T) {
	f := &fakeService{states: []svc.State{svc.StartPending, svc.Running, svc.Running, svc.StopPending, svc.Stopped}}
	if err := startAndWait(f); err != nil || f.starts != 1 || f.deletes != 0 {
		t.Fatalf("unexpected start: %v", err)
	}
	if err := stopAndDelete(f); err != nil || f.stops != 1 || f.deletes != 1 || len(f.states) != 0 {
		t.Fatalf("unexpected stop: %v", err)
	}
	f = &fakeService{states: []svc.State{svc.Stopped}}
	if err := startAndWait(f); err == nil || f.deletes != 1 {
		t.Fatal("failed startup did not remove the stopped service")
	}
	f = &fakeService{queryErr: windows.ERROR_ACCESS_DENIED}
	if err := startAndWait(f); err == nil || f.deletes != 0 {
		t.Fatal("changed service in unknown state")
	}
	if err := stopAndDelete(f); err == nil || f.deletes != 0 || f.stops != 0 {
		t.Fatal("stopped service in unknown state")
	}
	f = &fakeService{states: []svc.State{svc.Stopped}, startErr: windows.ERROR_ACCESS_DENIED}
	if err := startAndWait(f); err == nil || f.deletes != 1 {
		t.Fatal("could not roll back a failed start")
	}
}
