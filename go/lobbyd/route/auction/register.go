package auction

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wauction"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

// handleRegister implements POST /auction/register: escrow the product out of the seller's
// warehouse, charge the listing fee, and INSERT the LISTED row — one transaction.
//
// Flow: parse → session → board loaded (status first) → resolve product + itemtype gate →
// price bounds → max-listings gate → build diff (fee + escrow) → validate → DB atomic →
// memory mirror → Redis index (best-effort) → respond.
//
// The escrow is warehouse-ONLY (witem.ConsumeWarehouseFor): listing must never draw a
// shortfall from fleet cargo as a side effect. No trackDiff — escrowing OUT of the
// itemstore is not a GetItem acquisition (GetItem accumulates on itemstore ENTRY only).
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalAuctionBackend.cs#RegisterAsync — change both sides
func handleRegister(c *gin.Context) {
	packet := &c2l.FAuctionRegister{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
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

	if !cms.IsValidAuctionCategory(int32(packet.ProductCategory)) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	price := int64(packet.Price)

	// Resolve the product being listed: the item row (for the gate) plus, per category,
	// either the stack count or the unique instance whose state goes into `extra`.
	var row *cms.FItemRow
	var uitem *genv.FUniqueItem
	count := int(packet.Count)

	switch packet.ProductCategory {
	case cms.AuctionCategoryItem:
		row = cms.Item[packet.ProductNo]
		if row == nil || count < 1 {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
		if cms.IsUniqueType(row.ItemType) {
			// category says stackable but the item is unique — malformed request.
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
	case cms.AuctionCategoryUnique:
		if count != 1 {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
		item, ok := s.Store().Inven.MapByItemId[packet.ItemId]
		if !ok {
			rtutil.JsonSerr(c, serr.CodeItemNotFound)
			return
		}
		uitem = item.ToUniqueItem()
		if uitem == nil {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
		row = uitem.GetRow()
	default:
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// The itemtype gate (v1: goods only — wauction.ListableItemTypes).
	if !wauction.IsListable(row) {
		rtutil.JsonSerr(c, serr.CodeAuctionCannotUse)
		return
	}

	if !wauction.IsPriceInBounds(price) {
		rtutil.JsonSerr(c, serr.CodeAuctionNotRegisterablePrice)
		return
	}

	// Concurrent-listings cap (expired-but-uncollected LISTED entries still occupy slots).
	if wauction.CountListed(board) >= int(cms.AuctionMaxListingsPerUser) {
		rtutil.JsonSerr(c, serr.CodeAuctionCannotRegisterMore)
		return
	}

	// Build the diff: listing fee (Gold) + product escrow. Fee 0 (permil 0) skips the
	// vault write entirely.
	itemDiff := genv.NewItemDiff()
	if fee := wauction.ListingFee(price); fee > 0 {
		witem.SpendCurrency(s.Store().Inven, cms.ItemNoGold, int(fee), itemDiff)
	}

	extra := ""
	if uitem != nil {
		var err error
		if extra, err = wauction.MarshalExtra(uitem); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
			return
		}
		witem.ConsumeUniqueItemToDiff(uitem, itemDiff)
	} else {
		witem.ConsumeWarehouseFor(s.Store().Inven, row.No, count, itemDiff)
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	now := nowFn()
	product := &genv.FAuctionProduct{
		Id:       wauction.GenId(),
		ServerId: s.ServerId(),
		State:    cms.AuctionStateListed,
		// The nickname is denormalized into the listing here (register is the only INSERT
		// into `auctions`) — the Redis-served browse path has no nicknames join. The session
		// store always carries the name (login loads it), so no DB lookup is needed.
		SellerUserId:    s.UserId(),
		SellerName:      s.Store().User.Name,
		ProductCategory: packet.ProductCategory,
		ProductNo:       row.No,
		Price:           price,
		Count:           int32(count),
		Extra:           extra,
		CreateTime:      now.Add(activationDelay()),
		ExpirationTime:  now.Add(time.Duration(cms.AuctionListingDurationSec) * time.Second),
	}

	if err := wdb.SaveAuctionRegister(s.UserId(), itemDiff, product); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeAuctionSaveFailed, err)
		return
	}

	// Memory mirror (API flow step 5), then the browse index best-effort AFTER the commit.
	witem.ApplyToInventory(s, itemDiff)
	board.MyProducts[product.Id] = product
	registerToIndex(c, product)

	out := &l2c.FAuctionRegister{
		Product:  wauction.ToProtoAuctionProduct(product),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	c.JSON(http.StatusOK, out)
}
