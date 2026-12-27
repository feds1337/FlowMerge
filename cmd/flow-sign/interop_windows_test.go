package main

import (
	"bytes"
	"encoding/base64"
	"io"
	"net-merge/internal/flowupdate"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

// The publisher and client are independent executables. Exercise their wire
// format together, with a separate ephemeral DPAPI identity for this test.
func TestPublisherAndUpdateReader(t *testing.T) {
	dir := t.TempDir()
	keys := filepath.Join(dir, "test-keys")
	var output bytes.Buffer
	if err := run([]string{"init"}, keys, &output); err != nil {
		t.Fatal(err)
	}
	publicKey := strings.TrimSpace(output.String())
	if pub, err := base64.StdEncoding.DecodeString(publicKey); err != nil || len(pub) != 32 {
		t.Fatal("invalid public key")
	}
	path := filepath.Join(dir, "FlowMerge.exe")
	if err := os.WriteFile(path, []byte("test only: release payload"), 0600); err != nil {
		t.Fatal(err)
	}
	const repo = "Publisher/FlowMerge"
	if err := run([]string{"sign", "-repo", repo, "-version", "1.1.1", "-dir", dir}, keys, io.Discard); err != nil {
		t.Fatal(err)
	}
	manifest, err := os.ReadFile(filepath.Join(dir, "flowmerge.json"))
	if err != nil {
		t.Fatal(err)
	}
	sig, err := os.ReadFile(filepath.Join(dir, "flowmerge.sig"))
	if err != nil {
		t.Fatal(err)
	}
	rel, err := flowupdate.VerifySaved(repo, "1.1.0", publicKey, manifest, sig, path)
	if err != nil || rel.Version != "1.1.1" {
		t.Fatalf("publisher/update mismatch: %v", err)
	}
	if _, err := flowupdate.VerifySaved(repo, "1.1.1", publicKey, manifest, sig, path); err == nil {
		t.Fatal("replayed release")
	}
	if err := os.WriteFile(path, []byte("test only: release payloaD"), 0600); err != nil {
		t.Fatal(err)
	}
	if _, err := flowupdate.VerifySaved(repo, "1.1.0", publicKey, manifest, sig, path); err == nil {
		t.Fatal("tampered binary accepted")
	}
}
