package genv

import (
	"context"
	"fmt"
	"strconv"

	"fs1/cms"
	"fs1/common/wredis"
)

// FTownWorldStore is the go server's authority for the TOWN domain: a port's commerce
// development (level + exp), the per-user personal-investment accumulator, and the
// commerce-exp time-decay stamp. It is the GAIN/decay sibling of the trade 시세 domain
// (FTradeWorldStore): the trade subsystems (mean reversion, buy impact, buyableCount) READ a
// port's commerce level from here cross-domain, while invest (exp gain) and the realmd
// decay job (exp loss) are the WRITERS.
//
// Like FTradeWorldStore it is a stateless, package-level value (`TownWorldStore`) reading Redis per
// request — there is no in-memory model on the go side (the localbackend twin keeps the
// Secure* model; INTENTIONAL DIVERGENCE, see below).
//
// FROZEN ENCODING CONTRACTS (mirror of the 시세/tax hashes — do NOT reshape):
//   - commerce  : hash KEY = "townCommerce:{serverId}:{portNo}", FIELDs "level"/"exp",
//     VALUE = decimal string. Keyed per-(server,port) like 시세 (each port develops
//     independently), NOT one-hash-per-server like tax.
//   - accumulator: hash KEY = "townInvestAccum:{serverId}:{userId}", FIELD = portNo as a
//     decimal string, VALUE = the accumulated invest points as a decimal int64 string.
//     Keyed per-(server,USER) — each user's per-port totals live in their own hash.
//   - decay stamp: hash KEY = "townExpDecayLastAdvanced", FIELD = serverId decimal,
//     VALUE = unix-seconds stamp decimal. The decay cron's per-server downtime catch-up
//     anchor, sibling of the mean-reversion stamp on its OWN (~8h) cadence.
//
// Mirror of UWO townDevelopments / townUserInvestmentAccumPoints, narrowed to FS1's single
// commerce axis. SERVER-PARITY (INTENTIONAL DIVERGENCE): the localbackend twin keeps the
// same key/default contract in in-memory Secure* models backed by the SQLite redis table
// (single-player has no commerce growth, so it always reads the default); the economy math
// (Invest / CommerceLevelForExp / MaxCommerceExp) is the file-pair anchored twin of
// LocalBackendTradeEconomy.cs (forward anchors at those funcs below), while the route that
// charges gold is anchored route/town/invest.go ↔ LocalTownBackend.cs.
type FTownWorldStore struct{}

// defaultCommerceLevel / defaultCommerceExp are the "no commerce developed yet" baseline
// returned whenever the hash, a field, or the client is absent. level=1 is the minimum (a
// port always has at least the base commerce tier); exp=0 means no progress.
const (
	defaultCommerceLevel int32 = 1
	defaultCommerceExp   int32 = 0
)

// townExpDecayLastAdvancedKey is the frozen Redis hash holding each server's commerce-exp
// DECAY "last advanced" stamp (unix seconds) — the decay job's downtime catch-up anchor.
// It is the exact sibling of tradePricePercentLastAdvancedKey (trade.go) but for the
// SEPARATE decay cron: decay runs on its OWN cadence (cvar town.portLevelExpDecay.cron,
// ~8h) with its OWN stamp, independent of the 10-minute mean-reversion stamp.
//
// SERVER-PARITY (INTENTIONAL DIVERGENCE): the localbackend twin advances decay by
// WALL-CLOCK catch-up (no cron) — see LocalTradePricePercentCatchup's decay pass; same
// "catch up missed whole-intervals" intent, different clock + store.
const townExpDecayLastAdvancedKey = "townExpDecayLastAdvanced"

// FCommerce is a port's current commerce state: a level (1..max) with backing exp. Only
// Level feeds the trade 시세 recovery speed; Exp drives the lifecycle (gain + decay → level
// recompute) and the read seam returns both so a writer has the whole state in one read.
type FCommerce struct {
	Level int32
	Exp   int32
}

// FInvestResult is the post-apply commerce + accumulator state Invest returns, so the
// caller (the town/invest route) can build the response/sync without a second read.
type FInvestResult struct {
	Level int32 // the port's commerce level after the invest (recomputed from Exp)
	Exp   int32 // the port's commerce exp after the invest (clamped to [0, MaxCommerceExp])
	Accum int64 // the user's accumulated invest at this port after the invest (clamped to hardCap)
}

// TownWorldStore is the package-level town economy accessor (stateless; reads Redis).
var TownWorldStore = &FTownWorldStore{}

// townCommerceKey builds the frozen Redis hash key for one (server, port)'s commerce state.
func townCommerceKey(serverId cms.FServerId, portNo cms.FPortNo) string {
	return fmt.Sprintf("townCommerce:%d:%d", int(serverId), int(portNo))
}

// townInvestAccumKey builds the frozen Redis hash key for one (server, user)'s per-port
// accumulated-investment totals.
func townInvestAccumKey(serverId cms.FServerId, userId cms.FUserId) string {
	return fmt.Sprintf("townInvestAccum:%d:%d", int(serverId), int(userId))
}

// CommerceLevelForExp maps a commerce exp total to its level using the cms.PortLevel
// table: the level is the HIGHEST PortLevel.No whose RequiredTotalExp the exp meets or
// exceeds, clamped to [1, maxLevel]. PortLevel row 1 has RequiredTotalExp 0, so any
// exp >= 0 yields at least level 1 (the floor — a port always has the base commerce
// tier). An empty/absent table also yields 1. exp is assumed already clamped to
// [0, MaxCommerceExp]; the loop tolerates any value.
//
// NOTE on the FS1 vs UWO indexing: FS1's PortLevel defines lv1 RequiredTotalExp = 0
// (the floor), so the rule is "max No where exp >= RequiredTotalExp[No]" — NOT UWO's
// "first i where exp < accumulateExp[i]" loop, whose table had no lv1=0 floor row. The
// two produce different levels for the same table shape, so do not copy UWO's loop here.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalBackendTradeEconomy.cs#CommerceLevelForExp — change both sides
func CommerceLevelForExp(exp int32) int32 {
	level := defaultCommerceLevel // 1 floor (also the empty-table result)
	for _, row := range cms.PortLevelArr {
		if row == nil {
			continue
		}
		if exp >= row.RequiredTotalExp && int32(row.No) > level {
			level = int32(row.No)
		}
	}
	return level
}

// MaxCommerceExp is the upper clamp for commerce exp: the largest RequiredTotalExp in the
// cms.PortLevel table (the lv-max threshold). exp is capped here on every invest so a port
// at max level cannot bank unbounded exp — once at the cap, the decay job pulls it back
// down through the levels. Returns 0 only for an empty/absent table (then every port stays
// level 1). Computed from CMS each call (the table is tiny — ~10 rows — loaded once at boot).
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalBackendTradeEconomy.cs#MaxCommerceExp — change both sides
func MaxCommerceExp() int32 {
	var maxExp int32
	for _, row := range cms.PortLevelArr {
		if row != nil && row.RequiredTotalExp > maxExp {
			maxExp = row.RequiredTotalExp
		}
	}
	return maxExp
}

// GetCommerce returns the port's commerce level + exp. It reads the frozen Redis hash
// (townCommerceKey) fields "level" and "exp". Each field defaults INDEPENDENTLY: a nil
// client, an absent hash, an absent field, or a parse failure yields level=1 / exp=0 — a
// port with no commerce written never panics or mis-modulates the 시세 mean reversion (it
// simply recovers at the base speed). ctx is the caller's request/job-scoped context.
func (this *FTownWorldStore) GetCommerce(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo) FCommerce {
	key := townCommerceKey(serverId, portNo)
	// Defensive floor: readHashInt32 returns the default only on a nil client / absent field /
	// NON-numeric parse failure — a VALID-but-negative stored value ("-5") passes through. The go
	// writers (Invest, the decay cycle) never store a negative, but commerce LEVEL feeds
	// ComputeStability and EXP feeds the level recompute, so a corrupt / hand-edited negative must
	// not flow into the math. Clamp to the same baselines the defaults express: level >= 1 (the base
	// tier), exp >= 0.
	level := readHashInt32(ctx, key, "level", defaultCommerceLevel)
	if level < defaultCommerceLevel {
		level = defaultCommerceLevel
	}
	exp := readHashInt32(ctx, key, "exp", defaultCommerceExp)
	if exp < defaultCommerceExp {
		exp = defaultCommerceExp
	}
	return FCommerce{Level: level, Exp: exp}
}

// SetCommerce writes one port's commerce level + exp to the frozen Redis hash
// (townCommerceKey, fields "level" + "exp") in ONE HMSET — an ABSOLUTE overwrite for
// SEEDING and repair (tests seed known states through it; an ops tool may reset a port).
// It is NOT a gameplay writer: gameplay mutations go through the atomic ops (Invest's
// add-clamp, DecayCommercePermille) because the hash is shared across uncoordinated
// writers and an absolute overwrite would clobber a concurrent mutation. The caller
// supplies a (level, exp) pair that already agrees (level = CommerceLevelForExp(exp)) so
// no read can see a mismatch.
func (this *FTownWorldStore) SetCommerce(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo, level, exp int32) error {
	return wredis.HMSet(ctx, townCommerceKey(serverId, portNo), map[string]string{
		"level": strconv.Itoa(int(level)),
		"exp":   strconv.Itoa(int(exp)),
	})
}

// GetTownExpDecayLastAdvanced returns the unix-seconds stamp of the last decay cycle
// applied for this server, or 0 when absent / unparsable / Redis uninitialized — the decay
// job treats 0 as "first run: anchor to now, run one cycle" (mirrors the mean-reversion
// stamp's first-run rule).
func (this *FTownWorldStore) GetTownExpDecayLastAdvanced(ctx context.Context, serverId cms.FServerId) int64 {
	raw, err := wredis.HGet(ctx, townExpDecayLastAdvancedKey, strconv.Itoa(int(serverId)))
	if err != nil {
		return 0
	}
	v, perr := strconv.ParseInt(raw, 10, 64)
	if perr != nil {
		return 0
	}
	return v
}

// SetTownExpDecayLastAdvanced writes this server's decay last-advanced stamp (unix
// seconds). The decay job writes it AFTER applying the cycle(s); a crash mid-catch-up just
// re-runs the un-stamped cycles next fire (decay is idempotent toward 0 — over-application
// is self-limiting).
func (this *FTownWorldStore) SetTownExpDecayLastAdvanced(ctx context.Context, serverId cms.FServerId, unixSec int64) error {
	return wredis.HSet(ctx, townExpDecayLastAdvancedKey, strconv.Itoa(int(serverId)), strconv.FormatInt(unixSec, 10))
}

// Invest applies one commerce investment of `goldCount` units of ItemNoGold at one port for
// one user. It does NOT touch the player's inventory — the caller (route/town/invest.go)
// charges the gold first, then calls this AFTER the gold tx commits (genv is L1 and must
// not reach up into wdb). Steps, all against Redis:
//  1. investValue = goldCount × Const.InvestItemPointValue (gold→invest-point conversion).
//  2. division = investDivision(ccu) — bigger on busier servers, so the SAME invest grants
//     LESS exp at high CCU (anti-inflation; mirrors the 시세 recovery-speed CCU coupling).
//  3. addedExp = floor(investValue / division).
//  4. commerce: ONE atomic Lua step — exp' = clamp(exp + addedExp, 0, MaxCommerceExp),
//     level' derived from the PortLevel cuts INSIDE the step, level+exp written together.
//     Atomic because the commerce hash is per-(server,port), SHARED across users: the
//     per-session mutex serializes only ONE user, so concurrent invests from different
//     users (and the realmd decay job) are uncoordinated writers — a plain read-compute-
//     write here would silently lose one user's paid-for exp gain.
//  5. accum' = min(curAccum + investValue, Const.InvestAccumHardCap); written to the
//     per-user hash (session-serialized — no atomic step needed, see setInvestAccum).
//
// ccu is the server's live population (the realmd/lobbyd CCU source). A ccu <= 0 uses the
// default divisor (localbackend single-player parity — InvestExpDivisorDefault). A
// goldCount <= 0 is a no-op add that still returns the current state (the route rejects a
// non-positive / out-of-range count before charging, but the seam stays total). Returns the
// post-apply state; on a Redis write error the commerce/accum may be partially applied
// (best-effort, like the other post-commit trade writers), the returned state carries the
// INTENDED post-invest values, and the error is returned for logging.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalBackendTradeEconomy.cs#Invest — change both sides
// SERVER-PARITY (INTENTIONAL DIVERGENCE): the go side mutates commerce via the atomic
// wredis Lua step (concurrent cross-user writers); the localbackend twin keeps its plain
// in-memory Secure* read-modify-write — single-player has exactly one writer, so the
// atomicity machinery has nothing to defend there. The invest MATH (steps 1-3, 5 and the
// clamp/level rule) stays mirrored.
func (this *FTownWorldStore) Invest(ctx context.Context, serverId cms.FServerId, userId cms.FUserId, portNo cms.FPortNo, goldCount int64, ccu int32) (FInvestResult, error) {
	curAccum := this.GetInvestAccum(ctx, serverId, userId, portNo)

	investValue := goldCount * int64(cms.InvestItemPointValue)
	if investValue < 0 {
		investValue = 0
	}

	// addedExp = floor(investValue / division). division is >= InvestExpDivisorMin (>0) for any
	// ccu, so no divide-by-zero. Pre-clamped to maxExp: the stored exp clamps there anyway, and
	// keeping the numbers int32-scale honors the wredis tiered-op precision contract (Lua
	// float64 exactness).
	division := investDivision(ccu)
	addedExp := investValue / division
	maxExp := int64(MaxCommerceExp())
	if addedExp > maxExp {
		addedExp = maxExp
	}

	var firstErr error
	level, exp, cerr := wredis.HAddClampIntTier(ctx, townCommerceKey(serverId, portNo),
		"exp", "level", addedExp, 0, maxExp, int64(defaultCommerceLevel), portLevelTierCuts())
	if cerr != nil {
		// Commerce write failed (Redis blip / uninit client): fall back to read-compute so the
		// response still carries the INTENDED post-invest state; the error is returned for the
		// caller's log. Nothing is written on this path.
		firstErr = cerr
		cur := this.GetCommerce(ctx, serverId, portNo)
		newExp := int64(cur.Exp) + addedExp
		if newExp > maxExp {
			newExp = maxExp
		}
		level, exp = int64(CommerceLevelForExp(int32(newExp))), newExp
	}

	newAccum := curAccum + investValue
	if hardCap := int64(cms.InvestAccumHardCap); newAccum > hardCap {
		newAccum = hardCap
	}

	res := FInvestResult{Level: int32(level), Exp: int32(exp), Accum: newAccum}

	// Accumulator write, best-effort even after a commerce-write error so a commerce blip
	// doesn't also silently drop the accumulator update; the first error wins.
	if err := this.setInvestAccum(ctx, serverId, userId, portNo, newAccum); err != nil && firstErr == nil {
		firstErr = err
	}
	return res, firstErr
}

// DecayCommercePermille applies ONE commerce-exp decay tick to one port atomically:
// exp' = max(0, exp − ceil(exp × permille / 1000)), level re-derived from the PortLevel
// cuts, both written together in one Lua step. exp <= 0 (or an unwritten port) is a no-op
// that materializes nothing (decayed=false). Atomic for the same reason Invest's commerce
// write is — the realmd decay cron and cross-user invests are uncoordinated writers of the
// same shared hash, and the decay amount depends on the LIVE exp, so it must be computed
// inside the atomic step. The realmd decay cycle is the caller.
func (this *FTownWorldStore) DecayCommercePermille(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo, permille int32) (FCommerce, bool, error) {
	tier, value, decayed, err := wredis.HDecayPermilleTier(ctx, townCommerceKey(serverId, portNo),
		"exp", "level", int64(permille), int64(defaultCommerceLevel), portLevelTierCuts())
	if err != nil {
		return FCommerce{Level: defaultCommerceLevel, Exp: defaultCommerceExp}, false, err
	}
	return FCommerce{Level: int32(tier), Exp: int32(value)}, decayed, nil
}

// portLevelTierCuts builds the exp→level cut list for the atomic commerce ops from the
// cms.PortLevel table (Tier = PortLevel.No, MinValue = RequiredTotalExp) — the SAME
// highest-No-whose-RequiredTotalExp-is-met rule CommerceLevelForExp applies, evaluated
// INSIDE the atomic Lua step so the stored level always matches the exp that same step
// wrote. Rebuilt per call (the table is ~10 rows, loaded once at boot — same cost model
// as MaxCommerceExp).
func portLevelTierCuts() []wredis.FTierCut {
	cuts := make([]wredis.FTierCut, 0, len(cms.PortLevelArr))
	for _, row := range cms.PortLevelArr {
		if row == nil {
			continue
		}
		cuts = append(cuts, wredis.FTierCut{Tier: int64(row.No), MinValue: int64(row.RequiredTotalExp)})
	}
	return cuts
}

// GetInvestAccum reads one user's accumulated invest at one port from the frozen hash.
// Absent field / nil client / parse failure ⇒ 0 (no investment yet). Exported so the
// town/invest route can read the accum to compute the per-action min/max bound BEFORE
// charging gold (Invest itself re-reads it under the per-user session serialization).
func (this *FTownWorldStore) GetInvestAccum(ctx context.Context, serverId cms.FServerId, userId cms.FUserId, portNo cms.FPortNo) int64 {
	raw, err := wredis.HGet(ctx, townInvestAccumKey(serverId, userId), strconv.Itoa(int(portNo)))
	if err != nil {
		return 0
	}
	v, perr := strconv.ParseInt(raw, 10, 64)
	if perr != nil {
		return 0
	}
	return v
}

// setInvestAccum writes one user's accumulated invest at one port (absolute, clamped by the
// caller). The accumulator is per-USER, so there is no concurrent cross-user writer of this
// field; a single user's requests are serialized by the session lock, so a read-modify-write
// (GetInvestAccum in Invest, setInvestAccum here) needs no atomic Lua step (unlike the 시세
// hash, which has the concurrent cron + impact writers).
func (this *FTownWorldStore) setInvestAccum(ctx context.Context, serverId cms.FServerId, userId cms.FUserId, portNo cms.FPortNo, accum int64) error {
	return wredis.HSet(ctx, townInvestAccumKey(serverId, userId), strconv.Itoa(int(portNo)), strconv.FormatInt(accum, 10))
}

// readHashInt32 reads one decimal-int field from a Redis hash, returning def on a nil
// client (wredis normalizes to redis.Nil), an absent field, or a parse failure. Shared by
// the commerce read so a missing field never propagates an error to the hot path — the same
// default-on-any-miss contract as GetPercent/GetTaxPermille.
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

// investDivision returns the divisor that converts invest points to commerce exp
// (addedExp = floor(investValue / division)). It scales with server population so a busy
// server inflates the divisor (less exp per invest); an empty/zero population uses the flat
// default (the localbackend single-player case — CCU has no meaning there).
//
//	ccu <= 0 : InvestExpDivisorDefault
//	else     : clamp( ceil(InvestExpDivisorPopPermille/1000 × ccu),
//	                  InvestExpDivisorMin, InvestExpDivisorMax )
//
// Mirror of UWO's goverInvest division (InvestDevelopExpPer / Default / Min / Max). The
// result is always >= InvestExpDivisorMin (a positive CMS value), so the caller's divide is
// safe. ceilDiv lives in trade.go (shared genv helper).
func investDivision(ccu int32) int64 {
	if ccu <= 0 {
		return int64(cms.InvestExpDivisorDefault)
	}
	div := ceilDiv(int64(cms.InvestExpDivisorPopPermille)*int64(ccu), 1000)
	if lo := int64(cms.InvestExpDivisorMin); div < lo {
		div = lo
	}
	if hi := int64(cms.InvestExpDivisorMax); div > hi {
		div = hi
	}
	return div
}
