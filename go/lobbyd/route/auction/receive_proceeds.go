package auction

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wauction"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleReceiveProceeds implements POST /auction/receiveProceeds: collect the settlement of
// my SOLD listings — each transitions SOLD→DONE and the seller receives
// price − SaleCommission(price) in Gold, all in one transaction with one conditional
// UPDATE per listing as the final guards (explicit-collect settlement: buy never writes
// the seller's data; the seller pulls proceeds in their own session — no cross-user write).
//
// The listings are re-read from the DB, NOT the board: the board goes stale exactly here
// (another user's buy flipped my rows LISTED→SOLD while I was online).
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalAuctionBackend.cs#ReceiveProceedsAsync — change both sides
func handleReceiveProceeds(c *gin.Context) {
	packet := &c2l.FAuctionReceiveProceeds{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}
	if len(packet.Ids) == 0 {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	board := ensureBoard(c, s)
	if board == nil {
		return
	}

	// Dedupe defensively (a duplicated id would make its second conditional UPDATE match
	// 0 rows and roll back the whole collection).
	ids := make([]cms.FAuctionProductId, 0, len(packet.Ids))
	seen := make(map[cms.FAuctionProductId]bool, len(packet.Ids))
	for _, id := range packet.Ids {
		if !seen[id] {
			seen[id] = true
			ids = append(ids, id)
		}
	}

	// Validate every sale against the archive table and sum the proceeds. The board is not
	// trusted here — it goes stale exactly on this path (another user's buy moved my row to
	// the archive while I was online).
	products := make([]*genv.FAuctionProduct, 0, len(ids))
	var proceeds int64
	for _, id := range ids {
		p, err := wdb.LoadAuctionSale(id)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeAuctionLoadFailed, err)
			return
		}
		// Not mine (or another server's) = does not exist for this session.
		if p == nil || p.SellerUserId != s.UserId() || p.ServerId != s.ServerId() {
			rtutil.JsonSerr(c, serr.CodeAuctionNotFound)
			return
		}
		if p.State != cms.AuctionStateSold {
			rtutil.JsonSerr(c, serr.CodeAuctionNotSold)
			return
		}
		products = append(products, p)
		proceeds += p.Price - wauction.SaleCommission(p.Price)
	}

	// Gold credit through the standard grant pipeline (vault stack; no acquisition cost).
	// Part D detector is intentionally NOT wired here: this diff only ever carries Gold
	// (Money), which cannot fold cms.ExpItemNo.
	itemDiff := genv.NewItemDiff()
	if proceeds > 0 {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    cms.Item[cms.ItemNoGold],
			Amount: int(proceeds),
		}, itemDiff)
	}
	if err := witem.ValidateOptionalDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// GetItem 적립 (GO_RULE.md standing rule) — the proceeds Gold enters the vault
	// (mirror of trade/sell's gold-credit accumulation).
	trackDiff := genv.NewTrackDiff()
	if proceeds > 0 {
		wtrack.AccumulateToDiff(s, cms.TrackingTypeGetItem, int(proceeds), int(cms.ItemNoGold), 0, trackDiff)
	}

	if err := wdb.SaveAuctionReceiveProceeds(s.UserId(), itemDiff, trackDiff, ids); err != nil {
		rtutil.JsonSerr(c, classifyReceiveError(ids, serr.CodeAuctionSaveFailed))
		return
	}

	// Memory mirror: Gold + track, and the board entries flip to DONE (history rows now).
	witem.ApplyToInventory(s, itemDiff)
	wtrack.ApplyTrackDiff(s, trackDiff)
	for _, p := range products {
		done := *p
		done.State = cms.AuctionStateDone
		board.MyProducts[done.Id] = &done
	}

	out := &l2c.FAuctionReceiveProceeds{
		Ids:      ids,
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	if trackDiff.HasChange() {
		out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)
	}
	c.JSON(http.StatusOK, out)
}

// classifyReceiveError re-reads the batch's archived sales to name the guard that lost: a
// sale that is no longer SOLD (double-collect → DONE) explains the failed conditional
// UPDATE; otherwise the failure was a genuine DB error.
func classifyReceiveError(ids []cms.FAuctionProductId, fallback serr.ECodeType) serr.ECodeType {
	for _, id := range ids {
		p, err := wdb.LoadAuctionSale(id)
		if err != nil {
			return fallback
		}
		if p == nil {
			return serr.CodeAuctionNotFound
		}
		if p.State != cms.AuctionStateSold {
			return serr.CodeAuctionNotSold
		}
	}
	return fallback
}
