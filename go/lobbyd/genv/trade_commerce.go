package genv

import (
	"context"
	"fmt"
	"strconv"

	"fs1/cms"
	"fs1/common/wredis"
)

// Per-port commerce level (상업 레벨) read seam — the phase-2 input that, together
// with Port.TradePower and server CCU, modulates how fast a port's 시세 recovers
// toward 100 (see realmd/schedule/price_percent_mean_reversion.go ComputeStability).
// This file is the READ side only;
// the exp-gain + time-decay WRITER is phase 6 (see DEVELOPMENT_BACKLOG.md). Until
// then every port reads the default level=1/exp=0, so the recovery speed is the
// floor for all ports — correct "no commerce developed yet" behavior.
//
// FROZEN ENCODING CONTRACT (mirror of the 시세/tax hashes — do NOT reshape):
//   - Redis hash KEY   = "tradeCommerce:{serverId}:{portNo}"
//   - hash FIELD       = "level" and "exp"
//   - hash VALUE       = the value as a DECIMAL string ("3", "1500")
//
// Commerce is keyed per-(server,port) like 시세 (each port develops independently),
// NOT one-hash-per-server like tax. Mirror of UWO townDevelopments:{town}
// commerce/commerceLevel, narrowed to FS1's single commerce axis.
//
// SERVER-PARITY (INTENTIONAL DIVERGENCE): the localbackend twin keeps the same
// key/default contract in an in-memory Secure* model backed by the SQLite redis
// table (single-player has no commerce growth, so it always reads the default).

// defaultCommerceLevel / defaultCommerceExp are the "no commerce developed yet"
// baseline returned whenever the hash, a field, or the client is absent. level=1 is
// the minimum (a port always has at least the base commerce tier); exp=0 means no
// progress toward the next level.
const (
	defaultCommerceLevel int32 = 1
	defaultCommerceExp   int32 = 0
)

// FCommerce is a port's current commerce state: a level (1..max) with backing exp.
// Only Level feeds the phase-2 recovery speed; Exp is carried for the phase-6
// lifecycle (gain + decay → level recompute) and the read seam returns both so the
// future writer has the whole state without a second read shape.
type FCommerce struct {
	Level int32
	Exp   int32
}

// tradeCommerceKey builds the frozen Redis hash key for one (server, port)'s
// commerce state.
func tradeCommerceKey(serverId cms.FServerId, portNo cms.FPortNo) string {
	return fmt.Sprintf("tradeCommerce:%d:%d", int(serverId), int(portNo))
}

// GetCommerce returns the port's commerce level + exp. It reads the frozen Redis
// hash (tradeCommerceKey) fields "level" and "exp". Each field defaults
// INDEPENDENTLY: a nil client, an absent hash, an absent field, or a parse failure
// yields level=1 / exp=0 — a port with no commerce written never panics or
// mis-modulates the 시세 mean reversion (it simply recovers at the base speed). ctx is the
// caller's request/job-scoped context.
func (this *FTradeStore) GetCommerce(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo) FCommerce {
	key := tradeCommerceKey(serverId, portNo)
	return FCommerce{
		Level: readHashInt32(ctx, key, "level", defaultCommerceLevel),
		Exp:   readHashInt32(ctx, key, "exp", defaultCommerceExp),
	}
}

// readHashInt32 reads one decimal-int field from a Redis hash, returning def on a
// nil client (wredis normalizes to redis.Nil), an absent field, or a parse failure.
// Shared by the commerce read so a missing field never propagates an error to the
// hot path — the same default-on-any-miss contract as GetPercent/GetTaxPermille.
func readHashInt32(ctx context.Context, key, field string, def int32) int32 {
	raw, err := wredis.HGet(ctx, key, field)
	if err != nil {
		return def
	}
	v, perr := strconv.Atoi(raw)
	if perr != nil {
		return def
	}
	return int32(v)
}
