package wredis

import (
	"context"
	"errors"
	"testing"
	"time"

	"github.com/alicebob/miniredis/v2"
)

// TestLease_AcquireReleaseSemantics runs the real SET NX + compare-token-DEL Lua against
// miniredis: single-holder exclusivity, wrong-token release as a safe no-op, and
// re-acquirability after a correct release — the contract the realmd scheduler's per-fire
// double-run guard relies on.
func TestLease_AcquireReleaseSemantics(t *testing.T) {
	mr, err := miniredis.Run()
	if err != nil {
		t.Fatalf("miniredis.Run: %v", err)
	}
	defer mr.Close()
	if err := Init(&FConfig{Addr: mr.Addr()}); err != nil {
		t.Fatalf("wredis.Init(miniredis): %v", err)
	}
	defer Close()

	ctx := context.Background()
	const key = "realmd:jobLease:lease_test"

	// First acquire wins.
	ok, err := TryAcquireLease(ctx, key, "holderA", time.Minute)
	if err != nil || !ok {
		t.Fatalf("first acquire: ok=%v err=%v, want true/nil", ok, err)
	}
	// A second holder is refused while the lease is live.
	if ok, err = TryAcquireLease(ctx, key, "holderB", time.Minute); err != nil || ok {
		t.Fatalf("second acquire while held: ok=%v err=%v, want false/nil", ok, err)
	}
	// Releasing with the WRONG token must not free the lease (the expired-and-
	// re-acquired hazard the compare-token Lua exists for).
	if err := ReleaseLease(ctx, key, "holderB"); err != nil {
		t.Fatalf("wrong-token release: %v", err)
	}
	if ok, _ = TryAcquireLease(ctx, key, "holderB", time.Minute); ok {
		t.Fatal("wrong-token release freed the lease — compare-and-delete is broken")
	}
	// Releasing with the right token frees it for the next holder.
	if err := ReleaseLease(ctx, key, "holderA"); err != nil {
		t.Fatalf("release: %v", err)
	}
	if ok, err = TryAcquireLease(ctx, key, "holderB", time.Minute); err != nil || !ok {
		t.Fatalf("re-acquire after release: ok=%v err=%v, want true/nil", ok, err)
	}
	// TTL expiry frees it without any release.
	mr.FastForward(2 * time.Minute)
	if ok, err = TryAcquireLease(ctx, key, "holderC", time.Minute); err != nil || !ok {
		t.Fatalf("acquire after TTL expiry: ok=%v err=%v, want true/nil", ok, err)
	}
}

// TestLease_NoClient — without Init both helpers return ErrNoClient (the caller decides
// fail-open vs fail-closed; the scheduler fails open).
func TestLease_NoClient(t *testing.T) {
	if Client() != nil {
		t.Skip("a real client is installed — nil-client contract not testable here")
	}
	if _, err := TryAcquireLease(context.Background(), "k", "t", time.Minute); !errors.Is(err, ErrNoClient) {
		t.Fatalf("acquire without client: err=%v, want ErrNoClient", err)
	}
	if err := ReleaseLease(context.Background(), "k", "t"); !errors.Is(err, ErrNoClient) {
		t.Fatalf("release without client: err=%v, want ErrNoClient", err)
	}
}
