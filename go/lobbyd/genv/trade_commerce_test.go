package genv

// Unit tests for the commerce-level read seam (trade_commerce.go). Uses the
// in-memory wredis hash backend so the FROZEN encoding round-trips through the real
// HGet path; no cms needed (commerce is a runtime Redis value, not CMS data).

import (
	"context"
	"strconv"
	"testing"

	"fs1/cms"
	"fs1/common/wredis"
)

const tCommercePort cms.FPortNo = 880003

// installCommerce writes a commerce field via the FROZEN encoding
// (key=tradeCommerce:{serverId}:{portNo}, field=level|exp, value=decimal).
func installCommerce(t *testing.T, portNo cms.FPortNo, field string, value int32) {
	t.Helper()
	err := wredis.HSet(context.Background(), tradeCommerceKey(tServerId, portNo), field, strconv.Itoa(int(value)))
	if err != nil {
		t.Fatalf("install commerce %s: %v", field, err)
	}
}

// TestGetCommerce_AbsentDefaultsLv1Exp0 — an absent hash (backend installed, empty)
// ⇒ level 1 / exp 0.
func TestGetCommerce_AbsentDefaultsLv1Exp0(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	got := TradeStore.GetCommerce(context.Background(), tServerId, tCommercePort)
	if got.Level != 1 || got.Exp != 0 {
		t.Fatalf("absent commerce: want {lv1 exp0}, got {lv%d exp%d}", got.Level, got.Exp)
	}
}

// TestGetCommerce_NilClientDefaultsLv1Exp0 — no backend + wredis.Init not called ⇒
// the same lv1/exp0 default (never panics on a nil client).
func TestGetCommerce_NilClientDefaultsLv1Exp0(t *testing.T) {
	if wredis.Client() != nil {
		t.Skip("a real wredis client is initialized in this env; nil-client path not exercised")
	}
	got := TradeStore.GetCommerce(context.Background(), tServerId, tCommercePort)
	if got.Level != 1 || got.Exp != 0 {
		t.Fatalf("nil-client commerce: want {lv1 exp0}, got {lv%d exp%d}", got.Level, got.Exp)
	}
}

// TestGetCommerce_WriteThenRead_RoundTrip — written level+exp read back; each field
// defaults INDEPENDENTLY (writing only level still yields exp 0, and vice versa).
func TestGetCommerce_WriteThenRead_RoundTrip(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	installCommerce(t, tCommercePort, "level", 4)
	installCommerce(t, tCommercePort, "exp", 1500)
	got := TradeStore.GetCommerce(ctx, tServerId, tCommercePort)
	if got.Level != 4 || got.Exp != 1500 {
		t.Fatalf("round-trip commerce: want {lv4 exp1500}, got {lv%d exp%d}", got.Level, got.Exp)
	}

	// Per-field default: a different port with ONLY level written ⇒ exp falls back to 0.
	const portLevelOnly cms.FPortNo = 880004
	installCommerce(t, portLevelOnly, "level", 7)
	g2 := TradeStore.GetCommerce(ctx, tServerId, portLevelOnly)
	if g2.Level != 7 || g2.Exp != 0 {
		t.Fatalf("level-only commerce: want {lv7 exp0}, got {lv%d exp%d}", g2.Level, g2.Exp)
	}
}

// TestGetCommerce_ParseFailDefaults — a non-numeric stored value falls back to the
// default for that field (defensive against malformed Redis data).
func TestGetCommerce_ParseFailDefaults(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()
	if err := wredis.HSet(ctx, tradeCommerceKey(tServerId, tCommercePort), "level", "garbage"); err != nil {
		t.Fatalf("HSet: %v", err)
	}
	got := TradeStore.GetCommerce(ctx, tServerId, tCommercePort)
	if got.Level != 1 {
		t.Fatalf("parse-fail level: want default 1, got %d", got.Level)
	}
}
