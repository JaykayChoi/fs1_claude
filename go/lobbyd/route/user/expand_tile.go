// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalUserBackend.cs#LocalUserBackend — change both sides
package user

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleExpandTile expands the homestead owned area by ONE step (공관 tile expansion).
// The request carries NO body: the server owns the count and re-derives the next step
// from the stored users.homestead_expansion_count, so there is no client-supplied
// desired count to trust. It validates the user's level against the next TileExpansion
// row's UserLevelLimit, deducts that row's ItemNo × ItemAmount cost, increments +
// persists the count, and republishes the item delta.
//
// Modeled on facility/buy + crew/hire (single-item cost via witem consume +
// ValidateOptionalDiff) and user/prologue (single users-column write). This is a SPEND,
// not a grant — there is deliberately NO GetItem/track accumulation here (the consumed
// cost item is not an acquisition; mirrors handleLevelUpStorage, which likewise spends
// materials without a wtrack accumulate).
//
// INVARIANT: every failure path returns BEFORE any DB write or memory mutation.
//
// Flow (GO_RULE API Coding Flow): parse (empty packet) → session/store validate →
// derive next step → max/level/cost gates → single DB tx (users → items) → memory
// apply → respond.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalUserBackend.cs#ExpandTileAsync — change both sides
func handleExpandTile(c *gin.Context) {
	packet := &c2l.FExpandTile{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	// The next expansion step = current count + 1. TileExpansion rows are 1-indexed by
	// step number (No == step), so step N's row describes the Nth expansion's cost/gate.
	curr := s.HomesteadExpansionCount()
	next := curr + 1

	// Missing next-step row means the user is already at the maximum expansion (the last
	// TileExpansion row) — a routine, recoverable rejection the player can act on, so it
	// uses a specific handle:toast code (NEVER invalid_state, which would close the app).
	row, ok := cms.TileExpansion[cms.FTileExpansionNo(next)]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeTileExpansionMaxReached)
		return
	}

	// User-level gate: the next step's UserLevelLimit must be met. User level is derived
	// from cumulative Exp = the amount of the Exp vault item (cms.ExpItemNo, resolved by
	// ItemType==Exp at CMS load). When no Exp item is defined (ItemNoInvalid) the gate is
	// skipped — there is no Exp to gate on. Mirrors handleLevelUpStorage's exp read.
	if !cms.ExpItemNo.IsInvalid() {
		totalExp := int64(0)
		if expGroup, ok := s.Store().Inven.MapByItemNo[cms.ExpItemNo]; ok {
			totalExp = int64(expGroup.GetAmount())
		}
		if cms.UserLevelFromExp(totalExp) < row.UserLevelLimit {
			rtutil.JsonSerr(c, serr.CodeTileExpansionLevelRequired)
			return
		}
	}

	// Consume the expansion cost from the ITEMSTORE ONLY — a tile expansion never draws
	// from 선창 cargo (unlike facility/buy). Some rows may be free (ItemNo == 0 or
	// ItemAmount == 0) — then there is no consume and the item diff stays empty. Single-
	// item cost path mirrors crew/hire (GetStackable + CountByNo + ConsumeStackItemToDiff
	// + ValidateOptionalDiff), which is the buy.go witem/ValidateOptionalDiff idiom
	// specialized to one item (no FoldMaterialNeeds/cargo-fallback multi-material fold).
	itemDiff := genv.NewItemDiff()
	if !row.ItemNo.IsInvalid() && row.ItemAmount > 0 {
		stack := witem.GetStackable(s.Store().Inven, row.ItemNo)
		if stack == nil || witem.CountByNo(s.Store().Inven, row.ItemNo) < int(row.ItemAmount) {
			rtutil.JsonSerr(c, serr.CodeInsufficientItem)
			return
		}
		witem.ConsumeStackItemToDiff(stack, int(row.ItemAmount), itemDiff)
		// ValidateOptionalDiff runs the storage gate + insufficiency path; a true shortfall
		// is rejected with CodeInsufficientItem inside JsonSerrFull.
		if err := witem.ValidateOptionalDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}
	}

	// Persist in ONE transaction: the users count bump FIRST then the item spend rows,
	// respecting the RDB lock order (users(5) before items(8)). See wdb.SaveExpandTile.
	if err := wdb.SaveExpandTile(s.UserId(), next, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUserSaveFailed, err)
		return
	}

	// Save to memory ONLY after tx success (GO_RULE step 5): mirror the persisted count
	// into the store (so a subsequent expand in this session re-derives the correct next
	// step against fresh state, not a stale count) and apply the item consume.
	s.Store().User.HomesteadExpansionCount = next
	witem.ApplyToInventory(s, itemDiff)

	out := &l2c.FExpandTile{
		NewHomesteadExpansionCount: int32(next),
		// ItemDiffToProtoItems requires Applied state and flips it to Packetized, so it
		// must run AFTER ApplyToInventory (mirrors handleBuy/handleLevelUpStorage ordering).
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	c.JSON(http.StatusOK, out)
}
