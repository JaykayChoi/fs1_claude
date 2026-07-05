package town

import (
	"net/http"

	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/server"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"

	"github.com/gin-gonic/gin"
)

// handleInvest serves POST /secure/town/invest — the gold-consuming commerce investment.
// A player spends `gold_count` units of ItemNoGold at a port; that gold converts to invest
// points (investValue = gold_count × InvestItemPointValue) which raise the port's shared
// commerce exp (→ possibly its level, feeding the trade 시세 recovery speed) and add to the
// player's own per-port accumulated-investment total.
//
// It follows the canonical write-API flow (GO_RULE): parse → validate → gate → ONE-tx gold
// debit → mirror memory → post-commit economy apply → respond. Validation order is
// deterministic; every gate returns its OWN specific code while mutating NO state (the gold
// debit and the Redis economy write happen only after every gate passes):
//
//  1. param   — gold_count <= 0 → CodeInvalidParam (handle:close)
//  2. store   — ValidateStoreComplete (Store loaded) → CodeInvalidState
//  3. port    — unknown port → CodeInvalidParam
//  4. min/max — investValue outside [min, max] for the user's accum tier (investBounds) →
//               CodeTownInvestBelowMin / CodeTownInvestAboveMax (handle:toast)
//  5. gold    — insufficient gold → CodeInsufficientItem (handle:toast; the witem path)
//
// CRITICAL ordering: the commerce/accum effect (genv.TownWorldStore.Invest, a Redis write) is
// applied AFTER the gold tx commits + memory is mirrored, BEST-EFFORT — mirror of buy.go's
// post-commit ApplyImpact/AddBought. A Redis blip there only skips the commerce move (the
// gold is already debited durably); it can never leave gold and commerce inconsistent inside
// a half-failed tx. Invest returns the computed FInvestResult even on a write error, so the
// response always carries the intended new (level, exp, accum).
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalTownBackend.cs#InvestAsync — change both sides
// The localbackend route twin (the Steam-build authority that charges gold from the local
// SQLite item model + applies the same invest) is LocalTownBackend.InvestAsync — the file-pair
// twin of this handler.
func handleInvest(c *gin.Context) {
	packet := &c2l.FTownInvest{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}
	// gold_count is the gold the player spends (NOT investValue). int64 throughout the math.
	goldCount := int64(packet.GoldCount)
	if goldCount <= 0 {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	port, ok := cms.Port[packet.PortNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// investValue is the gold→invest-point conversion the bound + accum + exp gain all key on.
	investValue := goldCount * int64(cms.InvestItemPointValue)

	// Per-action min/max bound, derived from the user's CURRENT accumulated investment at this
	// port (read once here; Invest re-reads it under the per-user session serialization to apply).
	accum := genv.TownWorldStore.GetInvestAccum(c, s.ServerId(), s.UserId(), port.No)
	minVal, maxVal := investBounds(accum)
	if investValue < minVal {
		rtutil.JsonSerr(c, serr.CodeTownInvestBelowMin)
		return
	}
	if investValue > maxVal {
		rtutil.JsonSerr(c, serr.CodeTownInvestAboveMax)
		return
	}

	// Gold sufficiency + debit. GetStackable is table-agnostic (vault vs items resolved inside
	// the save); a nil stack means no gold at all. ConsumeStackItemToDiff builds the negative
	// delta; ValidateDiff enforces sufficiency (and the standing storage-capacity gate, a no-op
	// for a pure debit) — its CodeInsufficientItem is the gold-not-enough rejection.
	goldStack := witem.GetStackable(s.Store().Inven, cms.ItemNoGold)
	if goldStack == nil {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return
	}
	itemDiff := genv.NewItemDiff()
	witem.ConsumeStackItemToDiff(goldStack, int(goldCount), itemDiff)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// Single-table inventory transaction (gold debit; items lock rank 8). trackDiff is nil —
	// invest SPENDS gold, it never grants an item, so the GO_RULE GetItem hook does not apply.
	if err := wdb.SaveInventory(s.UserId(), itemDiff, nil, nil); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInventorySaveFailed, err)
		return
	}

	// Mirror the gold debit into memory (GO_RULE — never skip; the next API in this session
	// builds its 'can afford' against this state).
	witem.ApplyToInventory(s, itemDiff)

	// Post-commit, best-effort: apply the commerce-exp gain + accumulator in Redis. ccu from the
	// live server population (server.GetCcu — genv may not import the L5 social layer, so the
	// handler supplies it); a busier server grants less exp per invest (anti-inflation).
	ccu := int32(server.GetCcu(s.ServerId()))
	res, err := genv.TownWorldStore.Invest(c, s.ServerId(), s.UserId(), port.No, goldCount, ccu)
	if err != nil {
		zapper.Error("TownInvest apply failed",
			"UserId", s.NumUserId(),
			"PortNo", int(port.No),
			"GoldCount", goldCount,
			"Err", err.Error())
	}

	out := &l2c.FTownInvest{
		Level:    res.Level,
		Exp:      res.Exp,
		Accum:    cms.FI64Id(res.Accum),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	c.JSON(http.StatusOK, out)
}

// investBounds returns the per-action [min, max] bound (on investValue) for a user whose
// current accumulated investment at the port is `accum`. UWO GetInvestableMinMaxPoint:
//
//	min = clamp( InvestMinBase + InvestMinPerAccumStep × floor(accum / InvestAccumStep),
//	             <= InvestMinLimit )
//	max = min × InvestMaxMultiple
//
// All int64 — accum can reach InvestAccumHardCap and min × InvestMaxMultiple must not
// overflow. The minimum grows step-wise with how much the user has already invested here (a
// bigger investor must commit more per action), capped at InvestMinLimit so it never runs
// away; the maximum is a fixed multiple of the minimum.
func investBounds(accum int64) (minVal, maxVal int64) {
	steps := accum / int64(cms.InvestAccumStep)
	minVal = int64(cms.InvestMinBase) + int64(cms.InvestMinPerAccumStep)*steps
	if limit := int64(cms.InvestMinLimit); minVal > limit {
		minVal = limit
	}
	maxVal = minVal * int64(cms.InvestMaxMultiple)
	return minVal, maxVal
}
