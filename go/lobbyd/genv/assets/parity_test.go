package assets_test

import (
	"crypto/sha256"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"runtime"
	"testing"
)

func TestWorldTilemapParity(t *testing.T) {
	_, thisFile, _, _ := runtime.Caller(0)
	serverAsset := filepath.Join(filepath.Dir(thisFile), "worldTilemap.bin")

	// Walk up from go/lobbyd/genv/assets to the repo root, then down to the client asset.
	repoRoot := filepath.Join(filepath.Dir(thisFile), "..", "..", "..", "..")
	clientAsset := filepath.Join(repoRoot, "FS1", "Assets", "Content", "Ocean", "Data", "worldTilemap.bytes")

	serverHash := mustHash(t, serverAsset)
	clientHash := mustHash(t, clientAsset)

	if serverHash != clientHash {
		t.Fatalf("worldTilemap parity failure:\n  server: %s\n  client: %s\nRun: Copy-Item <client path> <server path>", serverHash, clientHash)
	}
}

func mustHash(t *testing.T, path string) string {
	t.Helper()
	f, err := os.Open(path)
	if err != nil {
		t.Fatalf("cannot open %s: %v", path, err)
	}
	defer f.Close()
	h := sha256.New()
	if _, err := io.Copy(h, f); err != nil {
		t.Fatalf("cannot hash %s: %v", path, err)
	}
	return fmt.Sprintf("%X", h.Sum(nil))
}
