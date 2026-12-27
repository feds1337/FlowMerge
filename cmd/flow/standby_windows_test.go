package main

import (
	"net-merge/internal/engine"
	"testing"
	"time"
)

func TestStandby(t *testing.T) {
	links := []engine.SlotStats{{Present: true, State: "up"}, {Present: true, State6: "up"}}
	p := linkPolicy{}
	now := time.Now()
	on, game := false, false
	tick := func(n int) {
		for range n {
			now = now.Add(time.Second)
			on = p.wantOn(now, on, game, links)
		}
	}
	tick(2)
	if on {
		t.Fatal("transient link")
	}
	now = now.Add(time.Hour)
	tick(1)
	if on {
		t.Fatal("sleep counted")
	}
	tick(2)
	if !on {
		t.Fatal("did not resume")
	}
	links[1].Present = false
	tick(18)
	if !on {
		t.Fatal("no hysteresis")
	}
	links[0].RateIn = 1e6
	tick(180)
	if !on {
		t.Fatal("download interrupted")
	}
	links[0].RateIn = 1400
	game = true
	tick(180)
	if !on {
		t.Fatal("game interrupted")
	}
	links[0].RateIn = 0
	tick(12)
	if on {
		t.Fatal("failed to bypass a single link")
	}
	links[1].Present = true
	tick(30)
	if !on {
		t.Fatal("failed to recover")
	}
}
