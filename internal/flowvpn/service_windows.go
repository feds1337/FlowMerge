package flowvpn

import (
	"context"
	"errors"
	"fmt"
	"io"
	"os/exec"
	"path/filepath"
	"strconv"
	"strings"
	"sync"
	"syscall"
	"time"
	"unsafe"

	"golang.org/x/sys/windows"
	"golang.org/x/sys/windows/svc"
	"golang.org/x/sys/windows/svc/mgr"
)

const (
	servicePrefix = "WireGuardTunnel$"
	serviceName   = servicePrefix + tunnelName
	statusAccess  = windows.SERVICE_QUERY_STATUS | windows.SERVICE_QUERY_CONFIG
)

var control sync.Mutex

// Use the trusted installation directory, never PATH or the working directory.
// Offline Authenticode verification also works without an Internet connection.
func verifyBinary(path string) error {
	if err := checkPath(filepath.Dir(path), true); err != nil {
		return err
	}
	if err := checkPath(path, false); err != nil {
		return err
	}
	name, err := windows.UTF16PtrFromString(path)
	if err != nil {
		return err
	}
	file := windows.WinTrustFileInfo{Size: uint32(unsafe.Sizeof(windows.WinTrustFileInfo{})), FilePath: name}
	request := windows.WinTrustData{
		Size: uint32(unsafe.Sizeof(windows.WinTrustData{})), UIChoice: windows.WTD_UI_NONE,
		UnionChoice: windows.WTD_CHOICE_FILE, FileOrCatalogOrBlobOrSgnrOrCert: unsafe.Pointer(&file),
		StateAction:      windows.WTD_STATEACTION_VERIFY,
		RevocationChecks: windows.WTD_REVOKE_NONE, ProvFlags: windows.WTD_CACHE_ONLY_URL_RETRIEVAL,
	}
	err = windows.WinVerifyTrustEx(windows.InvalidHWND, &windows.WINTRUST_ACTION_GENERIC_VERIFY_V2, &request)
	request.StateAction = windows.WTD_STATEACTION_CLOSE
	windows.WinVerifyTrustEx(windows.InvalidHWND, &windows.WINTRUST_ACTION_GENERIC_VERIFY_V2, &request)
	return err
}

func manager(access uint32) (*mgr.Mgr, error) {
	h, err := windows.OpenSCManager(nil, nil, windows.SC_MANAGER_CONNECT|access)
	if err != nil {
		return nil, err
	}
	return &mgr.Mgr{Handle: h}, nil
}

func open(m *mgr.Mgr, name string, access uint32) (*mgr.Service, error) {
	n, err := windows.UTF16PtrFromString(name)
	if err != nil {
		return nil, err
	}
	h, err := windows.OpenService(m.Handle, n, access)
	if errors.Is(err, windows.ERROR_SERVICE_DOES_NOT_EXIST) {
		return nil, nil
	}
	if err != nil {
		return nil, err
	}
	return &mgr.Service{Handle: h, Name: name}, nil
}

func ownedByFlow(c mgr.Config, p paths) bool {
	args, err := windows.DecomposeCommandLine(c.BinaryPathName)
	return err == nil && len(args) == 3 && strings.EqualFold(args[0], p.daemon) &&
		args[1] == "/tunnelservice" && strings.EqualFold(args[2], p.config) &&
		c.ServiceType == windows.SERVICE_WIN32_OWN_PROCESS && c.StartType == mgr.StartManual
}

// A matching service name alone is insufficient permission to stop or delete
// it. A manually created WireGuard profile might happen to use the same name.
func ownService(m *mgr.Mgr, p paths, access uint32) (*mgr.Service, error) {
	s, err := open(m, serviceName, statusAccess|access)
	if err != nil || s == nil {
		return nil, err
	}
	cfg, err := s.Config()
	if err != nil {
		s.Close()
		return nil, err
	}
	if !ownedByFlow(cfg, p) {
		s.Close()
		return nil, errors.New("another service already uses the name FlowPersonal")
	}
	return s, nil
}

// IsActive includes startup and shutdown to keep capture routes off while
// WireGuard is changing routes. It does not imply a successful handshake.
func IsActive() (bool, error) {
	p, err := systemPaths()
	if err != nil {
		return false, err
	}
	m, err := manager(0)
	if err != nil {
		return false, err
	}
	defer m.Disconnect()
	s, err := ownService(m, p, 0)
	if err != nil || s == nil {
		return false, err
	}
	defer s.Close()
	status, err := s.Query()
	return status.State != svc.Stopped && err == nil, err
}

// Poll only active services. Reuse the SCM page instead of allocating a list
// of every installed service and opening each tunnel on every dashboard tick.
var servicePage struct {
	sync.Mutex
	data [64 << 10]byte
}

// OtherActive never changes other profiles, including the WireGuard manager.
func OtherActive() (bool, error) {
	m, err := manager(windows.SC_MANAGER_ENUMERATE_SERVICE)
	if err != nil {
		return false, err
	}
	defer m.Disconnect()
	servicePage.Lock()
	defer servicePage.Unlock()
	buf := servicePage.data[:]
	var needed, returned, resume uint32
	for {
		err = windows.EnumServicesStatusEx(m.Handle, windows.SC_ENUM_PROCESS_INFO, windows.SERVICE_WIN32, windows.SERVICE_ACTIVE,
			&buf[0], uint32(len(buf)), &needed, &returned, &resume, nil)
		if err != nil && (!errors.Is(err, windows.ERROR_MORE_DATA) || returned == 0) {
			return false, err
		}
		rows := unsafe.Slice((*windows.ENUM_SERVICE_STATUS_PROCESS)(unsafe.Pointer(&buf[0])), int(returned))
		for _, row := range rows {
			if row.ServiceName == nil || *row.ServiceName != 'W' && *row.ServiceName != 'w' {
				continue
			}
			name := windows.UTF16PtrToString(row.ServiceName)
			if len(name) > len(servicePrefix) && strings.EqualFold(name[:len(servicePrefix)], servicePrefix) && !strings.EqualFold(name, serviceName) {
				return true, nil
			}
		}
		if err == nil {
			return false, nil
		}
	}
}

func ensureNoOtherTunnel() error {
	active, err := OtherActive()
	if err != nil {
		return err
	}
	if active {
		return errors.New("disconnect the other WireGuard tunnel first")
	}
	return nil
}

// Prepare validates everything possible before the caller pauses merging.
// It does not touch service state, routes, adapters, or the network.
func Prepare() error {
	control.Lock()
	defer control.Unlock()
	if !windows.GetCurrentProcessToken().IsElevated() {
		return errors.New("WireGuard requires administrator privileges")
	}
	p, err := systemPaths()
	if err != nil {
		return err
	}
	for _, exe := range []string{p.daemon, p.wg} {
		if err := verifyBinary(exe); err != nil {
			return fmt.Errorf("check your WireGuard installation (%s): %w", filepath.Base(exe), err)
		}
	}
	if active, err := IsActive(); err != nil {
		return err
	} else if active {
		return errors.New("the FlowPersonal tunnel is already running")
	}
	if err := ensureNoOtherTunnel(); err != nil {
		return err
	}
	plain, _, err := load()
	if err != nil {
		return err
	}
	defer clear(plain)
	if err := privateDir(filepath.Dir(p.config)); err != nil {
		return fmt.Errorf("securing the WireGuard directory: %w", err)
	}
	sealed, err := encrypt(plain, true)
	if err != nil {
		return fmt.Errorf("encrypting the profile: %w", err)
	}
	return atomicWrite(p.config, sealed)
}

// Start creates the official tunnel service with demand start. Unlike
// /installtunnelservice, it will not reconnect automatically after a reboot.
func Start() (err error) {
	control.Lock()
	defer control.Unlock()
	p, err := systemPaths()
	if err != nil {
		return err
	}
	if err = checkPath(filepath.Dir(p.config), true); err != nil {
		return err
	}
	if err = checkPath(p.config, false); err != nil {
		return err
	}
	defer func() {
		if err != nil {
			if active, queryErr := IsActive(); queryErr == nil && !active {
				err = errors.Join(err, removeConfig(p.config))
			}
		}
	}()
	if err = ensureNoOtherTunnel(); err != nil {
		return err
	}
	m, err := manager(windows.SC_MANAGER_CREATE_SERVICE)
	if err != nil {
		return err
	}
	defer m.Disconnect()
	s, err := ownService(m, p, windows.SERVICE_START|windows.SERVICE_STOP|windows.DELETE)
	if err != nil {
		return err
	}
	if s == nil {
		s, err = m.CreateService(serviceName, p.daemon, mgr.Config{
			ServiceType: windows.SERVICE_WIN32_OWN_PROCESS, StartType: mgr.StartManual,
			ErrorControl: mgr.ErrorNormal, Dependencies: []string{"Nsi", "TcpIp"},
			DisplayName: "WireGuard Tunnel: " + tunnelName, SidType: windows.SERVICE_SID_TYPE_UNRESTRICTED,
		}, "/tunnelservice", p.config)
		if err != nil {
			return fmt.Errorf("creating the WireGuard service: %w", err)
		}
	}
	defer s.Close()
	return startAndWait(s)
}

type serviceControl interface {
	Start(args ...string) error
	Query() (svc.Status, error)
	Control(svc.Cmd) (svc.Status, error)
	Delete() error
}

func startAndWait(s serviceControl) error {
	if err := s.Start(); err != nil && !errors.Is(err, windows.ERROR_SERVICE_ALREADY_RUNNING) {
		if st, e := s.Query(); e == nil && st.State == svc.Stopped {
			err = errors.Join(err, s.Delete())
		}
		return fmt.Errorf("starting WireGuard: %w", err)
	}
	for deadline := time.Now().Add(25 * time.Second); time.Now().Before(deadline); time.Sleep(200 * time.Millisecond) {
		status, queryErr := s.Query()
		if queryErr != nil {
			return queryErr
		}
		switch status.State {
		case svc.Running:
			return nil
		case svc.Stopped:
			return errors.Join(fmt.Errorf("WireGuard stopped during startup (Windows %d, WireGuard %d)", status.Win32ExitCode, status.ServiceSpecificExitCode), s.Delete())
		}
	}
	// Do not drop a possibly active kill switch in response to a timeout.
	return errors.New("WireGuard did not start within 25 seconds. Check the tunnel status")
}

func stopService(m *mgr.Mgr, p paths) error {
	s, err := ownService(m, p, windows.SERVICE_STOP|windows.DELETE)
	if err != nil || s == nil {
		return err
	}
	defer s.Close()
	return stopAndDelete(s)
}

func stopAndDelete(s serviceControl) error {
	for deadline := time.Now().Add(35 * time.Second); time.Now().Before(deadline); time.Sleep(200 * time.Millisecond) {
		st, err := s.Query()
		if err != nil {
			return err
		}
		if st.State == svc.Stopped {
			err = s.Delete()
			if errors.Is(err, windows.ERROR_SERVICE_MARKED_FOR_DELETE) {
				return nil
			}
			return err
		}
		if st.State != svc.StopPending && st.Accepts&svc.AcceptStop != 0 {
			_, err = s.Control(svc.Stop)
			if err != nil && !errors.Is(err, windows.ERROR_SERVICE_NOT_ACTIVE) && !errors.Is(err, windows.ERROR_SERVICE_CANNOT_ACCEPT_CTRL) {
				return err
			}
		}
	}
	return errors.New("WireGuard did not confirm shutdown within 35 seconds")
}

// Stop removes the service and machine copy only after a confirmed stop.
// Safe to call when Prepare succeeded but Start was cancelled.
func Stop() error {
	control.Lock()
	defer control.Unlock()
	p, err := systemPaths()
	if err != nil {
		return err
	}
	m, err := manager(0)
	if err != nil {
		return err
	}
	defer m.Disconnect()
	if err := stopService(m, p); err != nil {
		return fmt.Errorf("stopping WireGuard: %w", err)
	}
	return removeConfig(p.config)
}

// Handshake reads only the last handshake, never the private key. The
// timestamp is Unix seconds, or zero if the peer has not yet replied.
func Handshake() (int64, error) {
	p, err := systemPaths()
	if err != nil {
		return 0, err
	}
	if err := checkPath(p.wg, false); err != nil {
		return 0, err
	}
	ctx, cancel := context.WithTimeout(context.Background(), 3*time.Second)
	defer cancel()
	cmd := exec.CommandContext(ctx, p.wg, "show", tunnelName, "latest-handshakes")
	cmd.Dir = filepath.Dir(p.wg)
	cmd.SysProcAttr = &syscall.SysProcAttr{HideWindow: true, CreationFlags: windows.CREATE_NO_WINDOW}
	cmd.Stderr = io.Discard
	out, err := cmd.Output()
	if err != nil {
		return 0, fmt.Errorf("could not read the response from wg.exe: %w", err)
	}
	return parseHandshake(out)
}

func parseHandshake(data []byte) (int64, error) {
	fields := strings.Fields(string(data))
	if len(fields) == 2 && validKey([]byte(fields[0])) {
		ts, err := strconv.ParseInt(fields[1], 10, 64)
		if err == nil && ts >= 0 {
			return ts, nil
		}
	}
	return 0, errors.New("unexpected response from wg.exe")
}
