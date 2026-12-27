package engine

import (
	"net"
	"strconv"
	"sync"
	"testing"
	"time"

	"net-merge/internal/nics"
)

// Compare the constant-time busy count against the original full scan. Updating a
// byte counter alone must not change the result until the next scheduler sample.
func TestBusyMatchesFlowScan(t *testing.T) {
	link := nic("A", "10.0.0.1", 1)
	link.IP6 = net.ParseIP("2001:db8::1")
	s := NewScheduler([]nics.Nic{link})
	s.SetAuto(true)
	sl := s.slots[0]
	check := func() {
		t.Helper()
		for _, f := range []Family{Fam4, Fam6} {
			want := max(int64(0), sl.actF[f].Load()-int64(len(sl.flows[f])))
			for a := range sl.flows[f] {
				if a.idle < flowIdleAfter {
					want++
				}
			}
			if got := sl.busy(f); got != want {
				t.Fatalf("family %d: busy=%d, scan=%d", f, got, want)
			}
		}
	}
	for _, f := range []Family{Fam4, Fam6} {
		old := s.track(s.AcquireFor(f, nil), f)
		resumed := s.track(s.AcquireFor(f, nil), f)
		s.Tick(flowIdleAfter)
		check()
		s.AcquireFor(f, nil) // connecting
		resumed.bytes.Add(1024)
		check()
		s.Tick(time.Second)
		check()
		s.untrack(sl, f, old)
		check() // first half-close, before ReleaseFor
		s.ReleaseFor(sl, f)
		check()
		fresh := s.track(sl, f)
		s.untrack(sl, f, resumed)
		s.ReleaseFor(sl, f)
		check()
		s.Tick(flowIdleAfter)
		check()
		s.untrack(sl, f, fresh)
		s.ReleaseFor(sl, f)
		check()
	}
}

func TestBusyConcurrentChurn(t *testing.T) {
	s := NewScheduler([]nics.Nic{nic("A", "10.0.0.1", 1), nic("B", "10.0.0.2", 1)})
	s.SetAuto(true)
	var wg sync.WaitGroup
	for range 12 {
		wg.Go(func() {
			for i := range 500 {
				sl := s.Acquire(nil)
				a := s.track(sl, Fam4)
				if i%2 == 0 {
					a.bytes.Add(100)
				}
				if i%20 == 0 {
					s.Tick(flowIdleAfter)
				}
				s.untrack(sl, Fam4, a)
				s.Release(sl)
			}
		})
	}
	wg.Wait()
	for _, sl := range s.slots {
		if sl.busy(Fam4) != 0 || sl.actF[Fam4].Load() != 0 || len(sl.flows[Fam4]) != 0 {
			t.Fatalf("stale flow counts on %s", sl.Name)
		}
	}
}

func TestAcquireLargePoolAndFallback(t *testing.T) {
	var links []nics.Nic
	for i := range 12 {
		links = append(links, nic(strconv.Itoa(i), "10.0.0."+strconv.Itoa(i+1), 1))
	}
	s := NewScheduler(links)
	s.SetGameMode(true)
	for _, sl := range s.slots {
		sl.gameActive = true
	}
	// Every adapter is carrying a game. Keep all, including those past the local buffer.
	seen := make(map[*Slot]bool)
	for _, sl := range acquireN(s, len(links)) {
		seen[sl] = true
	}
	if len(seen) != len(links) {
		t.Fatalf("only %d of %d links used", len(seen), len(links))
	}
	// The last adapter now has a better probe tier. All previous candidates must go.
	last := s.slots[len(links)-1]
	s.SetState(last, Fam4, true)
	if s.Acquire(nil) != last {
		t.Fatal("better tier did not replace earlier candidates")
	}
}

// Measure the scheduler alone. Index 0 skips OS counters. No packets are sent.
func BenchmarkSchedule(b *testing.B) {
	for _, tc := range []struct {
		name  string
		open  int
		phone bool
	}{
		{"empty", 0, false},
		{"64", 64, false},
		{"1000", 1000, false},
		{"1000_phone_game", 1000, true},
	} {
		b.Run(tc.name, func(b *testing.B) {
			first, second := nic("A", "10.0.0.1", 1), nic("B", "10.0.0.2", 1)
			second.Phone = tc.phone
			s := NewScheduler([]nics.Nic{first, second})
			s.SetAuto(true)
			s.SetGameMode(tc.phone)
			for i := range tc.open {
				a := s.track(s.Acquire(nil), Fam4)
				if i%4 == 0 {
					a.bytes.Add(1024)
				}
			}
			s.Tick(flowIdleAfter)
			for _, sl := range s.slots {
				sl.peak[Fam4] = 1e6
			}
			tried := map[string]struct{}{}
			b.ReportAllocs()
			for b.Loop() {
				s.Release(s.Acquire(tried))
			}
		})
	}
}
