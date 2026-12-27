// FlowMerge communicates only over inherited anonymous pipes. No listener,
// network API, script or profile path supplied by another process.
package main

import (
	"bufio"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net"
	"os"
	"path/filepath"
	"sort"
	"time"
	"unsafe"

	"golang.org/x/sys/windows"
	"net-merge/internal/engine"
	"net-merge/internal/flowvpn"
	"net-merge/internal/logx"
	"net-merge/internal/nics"
	"net-merge/internal/platform"
	"net-merge/internal/state"
	"net-merge/internal/tun"
)

type request struct {
	Action   string
	TakeOver bool
	Enabled  bool
	Data     []byte
}
type report struct {
	Mode, Endpoint, Error, Warning, Reply                       string
	External, Profile, Game, Resume, Routes, Sample, ExternalOn bool
	Handshake                                                   int64
	Standby, Delayed                                            bool
	Links                                                       []engine.SlotStats
}
type system struct {
	sched   *engine.Scheduler
	tun     *tun.Tun
	probes  chan struct{}
	owns    bool
	preview bool
	policy  linkPolicy
}

func (s *system) external() bool { return !s.owns && platform.InstanceRunning() }
func (s *system) claim(takeOver bool) error {
	if s.owns {
		return nil
	}
	if s.external() {
		if !takeOver {
			return errors.New("net-merge is running. Choose a mode again and confirm the switch.")
		}
		// net-merge consumes this exact request in its own normal event loop.
		// CreateNew never truncates a pre-existing file or follows a file symlink.
		p := filepath.Join(state.DefaultDir(), "ctl", "quit")
		f, err := os.OpenFile(p, os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0600)
		if err != nil {
			return errors.New("Quit net-merge from the system tray and try again.")
		}
		f.Close()
		until := time.Now().Add(16 * time.Second)
		for platform.InstanceRunning() && time.Now().Before(until) {
			time.Sleep(175 * time.Millisecond)
		}
		if platform.InstanceRunning() {
			_ = os.Remove(p)
			return errors.New("net-merge is still running. Quit it from the system tray and try again.")
		}
	}
	key, _ := windows.UTF16PtrFromString("Global\\net-merge")
	handle, err := windows.CreateMutex(nil, false, key)
	if err != nil {
		if handle != 0 {
			windows.CloseHandle(handle)
		}
		return errors.New("Another instance of net-merge is using these connections.")
	}
	// Intentionally held for the session (including VPN mode).
	s.owns = true
	return nil
}

func (s *system) checkMerge() error {
	if err := platform.CheckDriver(); err != nil {
		return err
	}
	ns, err := nics.DiscoverNics(nil, nil)
	if err != nil {
		return err
	}
	if len(ns) == 0 {
		return errors.New("Connect a network adapter with internet access.")
	}
	s.sched.Update(ns)
	return nil
}

func (s *system) startMerge() error {
	s.policy = linkPolicy{}
	count := 0
	for _, n := range s.sched.Snapshot() {
		if n.Present {
			count++
		}
	}
	if count >= 2 {
		if err := s.tun.On(); err != nil {
			return err
		}
	}
	s.probes = make(chan struct{})
	go s.sched.RunProbes(s.probes)
	return nil
}
func (s *system) stopMerge() {
	if s.probes != nil {
		close(s.probes)
		s.probes = nil
	}
	if s.tun.IsOn() {
		s.tun.Close()
	}
}
func (s *system) prepareVPN() error       { return flowvpn.Prepare() }
func (s *system) startVPN() error         { return flowvpn.Start() }
func (s *system) stopVPN() error          { return flowvpn.Stop() }
func (s *system) otherVPN() (bool, error) { return flowvpn.OtherActive() }

// Check both /0 routes on our interface in the live Windows table, not just
// the config text. No external "what's my IP" test or third-party web service.
func hasDefault(index uint32, family uint16) bool {
	var table *windows.MibIpForwardTable2
	if windows.GetIpForwardTable2(family, &table) != nil || table == nil {
		return false
	}
	defer windows.FreeMibTable(unsafe.Pointer(table))
	for _, row := range table.Rows() {
		if row.InterfaceIndex == index && row.DestinationPrefix.PrefixLength == 0 {
			return true
		}
	}
	return false
}
func routesOK() bool {
	n, err := net.InterfaceByName("FlowPersonal")
	return err == nil && n.Flags&net.FlagUp != 0 && hasDefault(uint32(n.Index), windows.AF_INET) && hasDefault(uint32(n.Index), windows.AF_INET6)
}

type session struct {
	controller
	sys                             *system
	endpoint, warning               string
	lastCheck                       time.Time
	lastHandshakeRead, waitingSince time.Time
	handshake                       int64
	routes                          bool
	checked                         bool
}

func (s *session) refreshProfile() {
	endpoint, err := flowvpn.ProfileInfo()
	s.endpoint = endpoint
	if err != nil {
		s.endpoint = ""
	}
}

func (s *session) pollVPN(force bool) error {
	if s.sys.preview {
		return nil
	}
	if !force && !s.vpn && !s.merge && time.Since(s.lastCheck) < 2*time.Second {
		return nil
	}
	s.lastCheck = time.Now()
	active, err := flowvpn.IsActive()
	s.checked = err == nil
	if err != nil {
		s.handshake = 0
		s.routes = false
		return err
	}
	if !active && s.vpn {
		s.warning = "The WireGuard service stopped. Traffic may bypass the VPN."
		s.resume = false
	}
	s.vpn = active
	if !active {
		s.lastHandshakeRead = time.Time{}
		s.waitingSince = time.Time{}
		s.handshake = 0
		s.routes = false
		return nil
	}
	if s.merge {
		s.sys.stopMerge()
		s.merge = false
		s.warning = "A WireGuard tunnel appeared. Load balancing has stopped."
	}
	if !s.sys.owns && !s.sys.external() {
		_ = s.sys.claim(false)
	}
	s.routes = routesOK()
	// Don't spawn wg.exe every second for an established tunnel. Service
	// and route checks still run every tick through Windows APIs.
	age := time.Now().Unix() - s.handshake
	interval := 2 * time.Second
	if age >= 0 && age < 150 && s.routes {
		interval = 12 * time.Second
	}
	if time.Since(s.lastHandshakeRead) >= interval {
		s.handshake, err = flowvpn.Handshake()
		s.lastHandshakeRead = time.Now()
		if err != nil {
			s.handshake = 0
		}
	}
	if s.handshake > 0 && s.routes {
		s.waitingSince = time.Time{}
	} else if s.waitingSince.IsZero() {
		s.waitingSince = time.Now()
	}
	return nil
}

func (s *session) report(sample bool, reply string, actionErr error) report {
	v := report{Mode: "idle", External: s.sys.external(), Profile: s.endpoint != "", Endpoint: s.endpoint,
		Game: s.sys.sched.GameMode(), Sample: sample, Resume: s.resume, Reply: reply,
		Links: s.sys.sched.Snapshot(), Warning: s.warning}
	if !s.checked && !s.sys.preview {
		v.Warning = "Unable to verify the VPN service. Check WireGuard."
	}
	if v.External {
		if st, ok := state.Read(state.DefaultDir()); ok {
			v.ExternalOn = true
			v.Links = st.NICs
		}
	}
	if s.merge {
		v.Mode = "merge"
		v.Standby = !s.sys.tun.IsOn()
	}
	if s.vpn {
		v.Mode = "vpn"
		v.Handshake = s.handshake
		v.Routes = s.routes
		v.Delayed = !s.waitingSince.IsZero() && time.Since(s.waitingSince) > 25*time.Second
		if v.External {
			v.Warning = "net-merge is running at the same time. Quit it from the system tray."
		}
	}
	if actionErr != nil {
		v.Error = actionErr.Error()
	}
	sort.SliceStable(v.Links, func(i, j int) bool { return v.Links[i].Name < v.Links[j].Name })
	return v
}

func (s *session) command(r request) error {
	defer clear(r.Data)
	if s.sys.preview || !platform.IsAdmin() {
		return errors.New("Administrator privileges are required.")
	}
	if r.Action == "game" {
		s.sys.sched.SetGameMode(r.Enabled)
		return nil
	}
	// Stopping our own TUN never depends on SCM availability. Do not touch
	// any service that may have appeared since the last successful query.
	if (r.Action == "off" || r.Action == "quit") && s.merge && !s.vpn {
		s.warning = ""
		return s.change("off", false)
	}
	if err := s.pollVPN(true); err != nil {
		return err
	}
	if r.Action == "import" {
		if s.vpn {
			return errors.New("Disconnect the VPN before replacing your profile.")
		}
		if err := flowvpn.Save(r.Data); err != nil {
			return err
		}
		s.refreshProfile()
		if s.endpoint == "" {
			return errors.New("Could not read the saved profile.")
		}
		return nil
	}
	s.warning = ""
	if r.Action == "quit" {
		r.Action = "off"
	}
	err := s.change(r.Action, r.TakeOver)
	if e := s.pollVPN(true); e != nil {
		return errors.Join(err, e)
	}
	return err
}

func readCommands(in io.Reader, out chan<- request) {
	defer close(out)
	scan := bufio.NewScanner(in)
	scan.Buffer(make([]byte, 4096), 128*1024)
	for scan.Scan() {
		var cmd request
		err := json.Unmarshal(scan.Bytes(), &cmd)
		clear(scan.Bytes())
		if err != nil {
			cmd = request{Action: "invalid"}
		}
		out <- cmd
	}
}

func run(preview bool) error {
	ns, _ := nics.DiscoverNics(nil, nil)
	sched := engine.NewScheduler(ns)
	sched.SetAuto(true)
	sys := &system{sched: sched, tun: tun.New(engine.NewBalancer(sched)), preview: preview}
	s := session{controller: controller{net: sys}, sys: sys}
	s.refreshProfile()
	// EOF means the dashboard crashed. Undo merge routes, but never silently
	// tear down a running VPN. The next launch discovers the service again.
	defer func() {
		if s.merge {
			sys.stopMerge()
		}
	}()
	enc := json.NewEncoder(os.Stdout)
	cmds := make(chan request)
	go readCommands(os.Stdin, cmds)
	ticker := time.NewTicker(time.Second)
	defer ticker.Stop()
	last := time.Now()
	sched.Tick(time.Second)
	rescan := last
	if err := enc.Encode(s.report(false, "ready", s.pollVPN(true))); err != nil {
		return err
	}
	for {
		select {
		case r, ok := <-cmds:
			if !ok {
				return nil
			}
			if r.Action == "quit" && (preview || (!s.vpn && !s.merge)) {
				return nil
			}
			err := s.command(r)
			if err == nil && r.Action == "quit" {
				return nil
			}
			if outErr := enc.Encode(s.report(false, r.Action, err)); outErr != nil {
				return outErr
			}
		case <-ticker.C:
			now := time.Now()
			if now.Sub(rescan) >= 2800*time.Millisecond {
				if ns, err := nics.DiscoverNics(nil, nil); err == nil {
					sched.Update(ns)
				}
				rescan = now
			}
			sched.Tick(now.Sub(last))
			last = now
			vpnErr := s.pollVPN(false)
			if s.merge {
				if active, err := flowvpn.OtherActive(); active || err != nil || vpnErr != nil {
					sys.stopMerge()
					s.merge = false
					s.warning = "Another WireGuard tunnel started. Load balancing has stopped."
					if err != nil || vpnErr != nil {
						s.warning = "Unable to check WireGuard. Load balancing has stopped."
					}
				} else if err := sys.adjust(now); err != nil {
					sys.stopMerge()
					s.merge = false
					s.warning = "Could not resume load balancing. Try again."
				}
			}
			if err := enc.Encode(s.report(true, "", nil)); err != nil {
				return err
			}
		}
	}
}

func main() {
	logx.SetOutput(io.Discard)
	if len(os.Args) >= 3 && os.Args[1] == "updates" {
		status, err := updateCommand(os.Args[2:])
		if err != nil {
			status = updateResult{Error: err.Error()}
		}
		if json.NewEncoder(os.Stdout).Encode(status) != nil {
			os.Exit(1)
		}
		return
	}
	if len(os.Args) != 2 {
		os.Exit(2)
	}
	var err error
	switch os.Args[1] {
	case "session":
		if !platform.IsAdmin() {
			os.Exit(3)
		}
		err = run(false)
	case "monitor":
		err = run(true)
	case "provision":
		// Optional first-run, non-admin provisioning. Never put a key on argv.
		var b []byte
		b, err = io.ReadAll(io.LimitReader(os.Stdin, 65537))
		if err == nil && len(b) > 65536 {
			err = errors.New("The profile is too large.")
		}
		if err == nil {
			err = flowvpn.Save(b)
		}
		clear(b)
	default:
		os.Exit(2)
	}
	if err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
}
