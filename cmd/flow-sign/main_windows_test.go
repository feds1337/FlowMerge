package main

import (
	"bytes"
	"crypto/ed25519"
	"crypto/sha256"
	"encoding/base64"
	"encoding/json"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"testing"
)

func read(t *testing.T, dir, file string) []byte {
	t.Helper()
	data, err := os.ReadFile(filepath.Join(dir, file))
	if err != nil {
		t.Fatal(err)
	}
	return data
}

func TestPublisher(t *testing.T) {
	dir := t.TempDir()
	keys := filepath.Join(dir, "keys")
	if err := run([]string{"public"}, keys, io.Discard); err == nil {
		t.Fatal("implicitly initialized signing key")
	}
	var printed bytes.Buffer
	if err := run([]string{"init"}, keys, &printed); err != nil {
		t.Fatal(err)
	}
	pub, err := base64.StdEncoding.DecodeString(strings.TrimSpace(printed.String()))
	if err != nil || len(pub) != ed25519.PublicKeySize {
		t.Fatal("expected a public key only")
	}
	original := read(t, keys, keyFile)
	for _, cmd := range []string{"init", "public"} {
		var again bytes.Buffer
		if err := run([]string{cmd}, keys, &again); err != nil {
			t.Fatal(err)
		}
		if printed.String() != again.String() || !bytes.Equal(read(t, keys, keyFile), original) {
			t.Fatal("reinitialized")
		}
	}
	k, err := loadKey(keys, false)
	if err != nil {
		t.Fatal(err)
	}
	defer clear(k)
	if bytes.Contains(original, k[:ed25519.SeedSize]) || bytes.Contains(original, pub) {
		t.Fatal("unprotected key material")
	}
	payload := []byte("temp test data")
	if err := os.WriteFile(filepath.Join(dir, binaryName), payload, 0600); err != nil {
		t.Fatal(err)
	}
	for range 2 {
		if err := run([]string{"sign", "-repo", "Owner/FlowMerge", "-version", "1.1.0", "-dir", dir}, keys, io.Discard); err != nil {
			t.Fatal(err)
		}
	}
	data := read(t, dir, "flowmerge.json")
	signature, err := base64.StdEncoding.DecodeString(string(read(t, dir, "flowmerge.sig")))
	if err != nil || !ed25519.Verify(pub, data, signature) {
		t.Fatal("invalid signed manifest")
	}
	var m manifest
	sum := fmt.Sprintf("%x", sha256.Sum256(payload))
	if err := json.Unmarshal(data, &m); err != nil || m != (manifest{"1.1.0", "Owner/FlowMerge", sum, int64(len(payload))}) {
		t.Fatal("unexpected release manifest")
	}
	if string(read(t, dir, "SHA256SUMS.txt")) != sum+"  FlowMerge.exe\n" {
		t.Fatal("checksum format")
	}
}

func TestNoOverwrite(t *testing.T) {
	dir := t.TempDir()
	path := filepath.Join(dir, keyFile)
	sentinel := []byte("existing")
	if err := os.WriteFile(path, sentinel, 0600); err != nil {
		t.Fatal(err)
	}
	if err := generate(path); err == nil {
		t.Fatal("replaced an existing file")
	}
	if err := run([]string{"init"}, dir, io.Discard); err == nil {
		t.Fatal("accepted invalid key")
	}
	if !bytes.Equal(sentinel, read(t, dir, keyFile)) {
		t.Fatal("modified original file")
	}
	entries, err := os.ReadDir(dir)
	if err != nil || len(entries) != 1 {
		t.Fatal("temporary files left behind")
	}
}

func TestConcurrentInit(t *testing.T) {
	dir := filepath.Join(t.TempDir(), "keys")
	var wg sync.WaitGroup
	results := make([]bytes.Buffer, 5)
	for i := range results {
		wg.Go(func() {
			if err := run([]string{"init"}, dir, &results[i]); err != nil {
				t.Errorf("init: %v", err)
			}
		})
	}
	wg.Wait()
	for i := range results {
		if results[i].Len() == 0 || results[i].String() != results[0].String() {
			t.Fatal("distinct keys")
		}
	}
}

func TestRejectMetadata(t *testing.T) {
	dir := t.TempDir()
	if err := run([]string{"init"}, dir, io.Discard); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(dir, binaryName), []byte("temp"), 0600); err != nil {
		t.Fatal(err)
	}
	for _, pair := range [][2]string{{"other/Repo", "1.1.0"}, {"../FlowMerge", "1.1.0"}, {"owner/FlowMerge", "1.1.1-beta"}, {"owner/FlowMerge", "01.0.0"}, {"owner/FlowMerge", "v1.0.0"}} {
		if err := run([]string{"sign", "-repo", pair[0], "-version", pair[1], "-dir", dir}, dir, io.Discard); err == nil {
			t.Errorf("accepted %v", pair)
		}
	}
	if _, err := os.Stat(filepath.Join(dir, "flowmerge.sig")); !os.IsNotExist(err) {
		t.Fatal("signed rejected metadata")
	}
}
