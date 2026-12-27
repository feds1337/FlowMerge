// Package flowvpn controls FlowMerge's dedicated, full-tunnel WireGuard profile.
package flowvpn

import (
	"bytes"
	"encoding/base64"
	"errors"
	"fmt"
	"net"
	"net/netip"
	"strconv"
	"strings"
)

const maxProfile = 64 << 10

// canonical builds a new config from an allowlist. Never forward an imported
// file verbatim to a LocalSystem service or echo a rejected value in errors.
func canonical(raw []byte) (config []byte, endpoint string, err error) {
	if len(raw) == 0 || len(raw) > maxProfile || bytes.IndexByte(raw, 0) >= 0 {
		return nil, "", errors.New("expected a UTF-8 WireGuard profile of at most 64 KiB")
	}
	raw = bytes.TrimPrefix(raw, []byte{0xef, 0xbb, 0xbf})
	section := ""
	fields := make(map[string][]byte)
	for i, line := range bytes.Split(raw, []byte("\n")) {
		line, _, _ = bytes.Cut(line, []byte("#"))
		// Some chat clients add Markdown hard line breaks.
		line = bytes.TrimSpace(bytes.TrimSuffix(bytes.TrimSpace(line), []byte("\\")))
		if len(line) == 0 {
			continue
		}
		if bytes.EqualFold(line, []byte("[Interface]")) && section == "" {
			section = "interface"
			continue
		}
		if bytes.EqualFold(line, []byte("[Peer]")) && section == "interface" {
			section = "peer"
			continue
		}
		name, value, ok := bytes.Cut(line, []byte("="))
		field := strings.ToLower(string(bytes.TrimSpace(name)))
		value = bytes.TrimSpace(value)
		valid := section == "interface" && (field == "privatekey" || field == "address" || field == "dns") ||
			section == "peer" && (field == "publickey" || field == "allowedips" || field == "endpoint" || field == "persistentkeepalive")
		if !valid || !ok || len(value) == 0 || fields[field] != nil || bytes.ContainsAny(value, "\r\n") {
			return nil, "", fmt.Errorf("invalid or duplicate entry on profile line %d", i+1)
		}
		fields[field] = value
	}
	if len(fields) != 7 {
		return nil, "", errors.New("the profile requires PrivateKey, Address, DNS, PublicKey, AllowedIPs, Endpoint and PersistentKeepalive")
	}
	if !validKey(fields["privatekey"]) || !validKey(fields["publickey"]) {
		return nil, "", errors.New("invalid WireGuard key format")
	}
	// Require working dual-stack addressing and exactly both /0 routes.
	var v4, v6 netip.Prefix
	for _, s := range strings.Split(string(fields["address"]), ",") {
		p, err := netip.ParsePrefix(strings.TrimSpace(s))
		if err != nil || !validIP(p.Addr()) || p.Bits() == 0 || (p.Addr().Is4() && v4.IsValid()) || (p.Addr().Is6() && v6.IsValid()) {
			return nil, "", errors.New("invalid Address field")
		}
		if p.Addr().Is4() {
			v4 = p
		} else {
			v6 = p
		}
	}
	if !v4.IsValid() || !v6.IsValid() {
		return nil, "", errors.New("include both IPv4 and IPv6 in Address")
	}
	var dns []string
	for _, s := range strings.Split(string(fields["dns"]), ",") {
		addr, err := netip.ParseAddr(strings.TrimSpace(s))
		if err != nil || !validIP(addr) || len(dns) >= 8 {
			return nil, "", errors.New("invalid IP addresses in DNS")
		}
		dns = append(dns, addr.String())
	}
	routes := strings.Split(string(fields["allowedips"]), ",")
	for i := range routes {
		routes[i] = strings.TrimSpace(routes[i])
	}
	if len(routes) != 2 || !(routes[0] == "0.0.0.0/0" && routes[1] == "::/0" || routes[1] == "0.0.0.0/0" && routes[0] == "::/0") {
		return nil, "", errors.New("a full tunnel requires AllowedIPs = 0.0.0.0/0, ::/0")
	}
	endpoint = string(fields["endpoint"])
	host, port, splitErr := net.SplitHostPort(endpoint)
	n, portErr := strconv.ParseUint(port, 10, 16)
	if splitErr != nil || portErr != nil || n == 0 || !validHost(host) {
		return nil, "", errors.New("invalid host or port in Endpoint")
	}
	endpoint = net.JoinHostPort(host, strconv.FormatUint(n, 10))
	keepalive, err := strconv.ParseUint(string(fields["persistentkeepalive"]), 10, 16)
	if err != nil {
		return nil, "", errors.New("invalid PersistentKeepalive value")
	}
	// Keep the private key out of immutable formatted strings.
	config = make([]byte, 0, 1024)
	config = append(config, "[Interface]\nPrivateKey = "...)
	config = append(config, fields["privatekey"]...)
	config = fmt.Appendf(config, "\nAddress = %s, %s\nDNS = %s\n\n[Peer]\nPublicKey = %s\nAllowedIPs = 0.0.0.0/0, ::/0\nEndpoint = %s\nPersistentKeepalive = %d\n",
		v4, v6, strings.Join(dns, ", "), fields["publickey"], endpoint, keepalive)
	return config, endpoint, nil
}

func validKey(key []byte) bool {
	if len(key) != 44 || key[43] != '=' {
		return false
	}
	var b [33]byte
	defer clear(b[:])
	n, err := base64.StdEncoding.Strict().Decode(b[:], key)
	return err == nil && n == 32 && b != [33]byte{}
}

func validIP(ip netip.Addr) bool {
	return ip.IsGlobalUnicast() && !ip.Is4In6() && ip.Zone() == ""
}

func validHost(host string) bool {
	if ip, err := netip.ParseAddr(host); err == nil {
		return validIP(ip)
	}
	if len(host) > 253 || strings.Trim(host, "0123456789.") == "" {
		return false
	}
	for _, label := range strings.Split(host, ".") {
		if len(label) == 0 || len(label) > 63 || label[0] == '-' || label[len(label)-1] == '-' {
			return false
		}
		for _, c := range label {
			if !(c >= '0' && c <= '9' || c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c == '-') {
				return false
			}
		}
	}
	return true
}
