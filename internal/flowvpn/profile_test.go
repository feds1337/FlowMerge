package flowvpn

import (
	"bytes"
	"encoding/base64"
	"fmt"
	"strings"
	"testing"
)

func fixtureKey(v byte) string {
	return base64.StdEncoding.EncodeToString(bytes.Repeat([]byte{v}, 32))
}

func fixture() string {
	return fmt.Sprintf("[Interface]\nPrivateKey = %s\nAddress = 10.0.0.2/32, fd00:12::2/128\nDNS = 192.0.2.53, 2001:db8::53\n\n[Peer]\nPublicKey = %s\nAllowedIPs = 0.0.0.0/0, ::/0\nEndpoint = 192.0.2.16:51820\nPersistentKeepalive = 25\n", fixtureKey(17), fixtureKey(42))
}

func TestCanonicalChatAndWindows(t *testing.T) {
	want := fixture()
	for _, raw := range []string{
		want, strings.ReplaceAll(want, "\n", "\r\n"),
		"\ufeff" + strings.ReplaceAll(want, "\n", "\\\r\n"),
		strings.Replace(want, "0.0.0.0/0, ::/0", "::/0,0.0.0.0/0 # full", 1),
		strings.Replace(want, "10.0.0.2/32, fd00:12::2/128", "fd00:12::2/128,10.0.0.2/32", 1),
	} {
		got, endpoint, err := canonical([]byte(raw))
		if err != nil || endpoint != "192.0.2.16:51820" || string(got) != want {
			t.Fatalf("canonicalization failed: %v", err)
		}
	}
	for _, ep := range []string{"vpn.test:443", "[2001:db8::10]:1111"} {
		_, got, err := canonical([]byte(strings.Replace(want, "192.0.2.16:51820", ep, 1)))
		if err != nil || got != ep {
			t.Errorf("endpoint %s rejected: %v", ep, err)
		}
	}
}

func TestRejectUnsafeAndIncomplete(t *testing.T) {
	good := fixture()
	for _, bad := range [][2]string{
		{"[Peer]", "[Peer]\n[Peer]"},
		{"[Peer]", "PreUp = unsafe\n[Peer]"},
		{"[Peer]", "Table = off\n[Peer]"},
		{"[Peer]", "DNS = 192.0.2.33\n[Peer]"},
		{"[Peer]", "[Peer]\nPostDown = unsafe"},
		{"[Peer]", "[Peer]\nPostUp = unsafe"},
		{"[Peer]", "[Peer]\nPreDown = unsafe"},
		{"[Peer]", "[Peer]\nPresharedKey = " + fixtureKey(21)},
		{"10.0.0.2/32, ", ""},
		{"fd00:12::2/128", "fd00:12::2/129"},
		{"192.0.2.53", "private.test"},
		{"192.0.2.53", "192.0.2.53\rPostUp = unsafe"},
		{"0.0.0.0/0, ::/0", "0.0.0.0/0"},
		{"0.0.0.0/0", "0.0.0.0/1, 128.0.0.0/1"},
		{"::/0", "::/0, 10.0.0.0/8"},
		{"192.0.2.16:51820", "192.0.2.16:0"},
		{"192.0.2.16:51820", "0.0.0.0:51820"},
		{"192.0.2.16:51820", "[fe80::1%eth0]:1111"},
		{"192.0.2.16:51820", "192.0.2.16:65536"},
		{"192.0.2.16:51820", "bad name:512"},
		{"192.0.2.16:51820", "host:23\x00attack"},
		{"PersistentKeepalive = 25", "PersistentKeepalive = 65536"},
		{"PersistentKeepalive = 25", ""},
		{fixtureKey(17), "!" + fixtureKey(17)[1:]},
		{fixtureKey(42), fixtureKey(0)},
		{"PrivateKey", "Private-Key"},
		{"[Interface]", strings.Repeat(" ", maxProfile) + "[Interface]"},
	} {
		b := strings.Replace(good, bad[0], bad[1], 1)
		got, ep, err := canonical([]byte(b))
		if err == nil || len(got) != 0 || ep != "" {
			t.Errorf("accepted invalid %q", bad[0])
			continue
		}
		if strings.Contains(err.Error(), fixtureKey(17)) {
			t.Fatal("error disclosed a key")
		}
	}
}
