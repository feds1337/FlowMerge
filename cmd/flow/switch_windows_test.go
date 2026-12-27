package main

import (
	"errors"
	"reflect"
	"testing"
)

type simulated struct {
	ops   []string
	fail  string
	other bool
}

func (f *simulated) action(op string) error {
	f.ops = append(f.ops, op)
	if op == f.fail {
		return errors.New("failed")
	}
	return nil
}
func (f *simulated) checkMerge() error       { return f.action("check") }
func (f *simulated) startMerge() error       { return f.action("merge") }
func (f *simulated) stopMerge()              { _ = f.action("close") }
func (f *simulated) otherVPN() (bool, error) { return f.other, f.action("other") }
func (f *simulated) prepareVPN() error       { return f.action("prepare") }
func (f *simulated) startVPN() error         { return f.action("connect") }
func (f *simulated) stopVPN() error          { return f.action("disconnect") }
func (f *simulated) claim(take bool) error {
	if take {
		return f.action("take")
	}
	return f.action("claim")
}
func TestTransitions(t *testing.T) {
	for _, tt := range []struct {
		from, to, fail, end string
		operations          []string
	}{
		{"idle", "vpn", "", "vpn", []string{"other", "prepare", "claim", "connect"}},
		{"merge", "vpn", "", "vpn", []string{"other", "prepare", "claim", "close", "connect"}},
		{"merge", "vpn", "prepare", "merge", []string{"other", "prepare"}},
		{"merge", "vpn", "claim", "merge", []string{"other", "prepare", "claim", "disconnect"}},
		{"merge", "vpn", "connect", "idle", []string{"other", "prepare", "claim", "close", "connect"}},
		{"vpn", "merge", "check", "vpn", []string{"other", "check"}},
		{"vpn", "merge", "disconnect", "vpn", []string{"other", "check", "claim", "disconnect"}},
		{"vpn", "merge", "", "merge", []string{"other", "check", "claim", "disconnect", "merge"}},
		{"vpn", "off", "", "idle", []string{"disconnect"}},
		{"merge", "off", "", "idle", []string{"close"}},
		{"vpn", "vpn", "", "vpn", nil},
		{"idle", "off", "", "idle", nil},
	} {
		t.Run(tt.from+"_"+tt.to+"_"+tt.fail, func(t *testing.T) {
			f := &simulated{fail: tt.fail}
			c := controller{net: f, merge: tt.from == "merge", vpn: tt.from == "vpn"}
			err := c.change(tt.to, false)
			if (tt.fail == "") != (err == nil) || !reflect.DeepEqual(tt.operations, f.ops) || (tt.end == "vpn") != c.vpn || (tt.end == "merge") != c.merge {
				t.Fatalf("got %+v, ops %v, err %v", c, f.ops, err)
			}
		})
	}
}
func TestOtherTunnel(t *testing.T) {
	f := &simulated{other: true}
	c := controller{net: f}
	for _, mode := range []string{"vpn", "merge"} {
		if c.change(mode, true) == nil || c.merge || c.vpn {
			t.Fatal("conflict not prevented")
		}
	}
	if len(f.ops) != 2 {
		t.Fatal(f.ops)
	}
}
func TestTakeoverAfterValidation(t *testing.T) {
	f := &simulated{}
	c := controller{net: f}
	if c.change("vpn", true) != nil || !reflect.DeepEqual(f.ops, []string{"other", "prepare", "take", "connect"}) {
		t.Fatal(f.ops)
	}
}
