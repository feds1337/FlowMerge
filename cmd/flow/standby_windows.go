package main

import (
	"net-merge/internal/engine"
	"time"
)

// A single usable connection is faster on the Windows path. Leave ongoing
// transfers alone and require consecutive samples before changing the routes.
type linkPolicy struct {
	ready, quiet           int
	lastChange, lastSample time.Time
}

func (p *linkPolicy) wantOn(now time.Time, on, game bool, links []engine.SlotStats) bool {
	if now.Sub(p.lastSample) > 2500*time.Millisecond {
		p.ready, p.quiet = 0, 0
	}
	p.lastSample = now
	count := 0
	var rate float64
	for _, l := range links {
		if !l.Present {
			continue
		}
		if l.State == "up" || l.State6 == "up" {
			count++
		}
		rate += l.RateIn + l.RateOut
	}
	if count >= 2 {
		p.ready++
		p.quiet = 0
	} else {
		p.ready = 0
		if rate < 50000 && (!game || rate == 0) {
			p.quiet++
		} else {
			p.quiet = 0
		}
	}
	if now.Sub(p.lastChange) < 30*time.Second {
		return on
	}
	if (on && p.quiet >= 12) || (!on && p.ready >= 3) {
		p.lastChange = now
		p.ready, p.quiet = 0, 0
		return !on
	}
	return on
}
func (s *system) adjust(now time.Time) error {
	on := s.tun.IsOn()
	want := s.policy.wantOn(now, on, s.sched.GameMode(), s.sched.Snapshot())
	if on == want {
		return nil
	}
	if want {
		return s.tun.On()
	}
	s.tun.Close()
	return nil
}
