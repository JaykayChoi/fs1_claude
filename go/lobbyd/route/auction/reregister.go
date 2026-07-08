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

// handleReregister implements POST /auction/reregister: relist my EXPIRED (still LISTED)
// listing with a new price — the listing fee is charged again and the activation/expiry
// clock restarts, in one transaction whose final statement is the conditional refresh
// (mine + LISTED + unclaimed). Only expired listings qualify (an active listing must be
// cancelled and re-registered to change its price — reference-faithful).
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalAuctionBackend.cs#ReregisterAsync — change both sides
func handleReregister(c *gin.Context) {
	packet := &c2l.FAuctionReregister{}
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

	p, ok := board.MyProducts[packet.Id]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeAuctionNotFound)
		return
	}
	if p.State != cms.AuctionStateListed {
		rtutil.JsonSerr(c, serr.CodeAuctionAlreadySold)
		return
	}

	now := nowFn()
	if p.ExpirationTime.After(now) {
		rtutil.JsonSerr(c, serr.CodeAuctionNotExpired)
		return
	}

	price := int64(packet.Price)
	if !wauction.IsPriceInBounds(price) {
		rtutil.JsonSerr(c, serr.CodeAuctionNotRegisterablePrice)
		return
	}

	// The listing fee is charged AGAIN on reregister (same rule as register; permil 0 →
	// no charge and the diff stays empty, hence ValidateOptionalDiff).
	itemDiff := genv.NewItemDiff()
	if fee := wauction.ListingFee(price); fee > 0 {
		witem.SpendCurrency(s.Store().Inven, cms.ItemNoGold, int(fee), itemDiff)
	}
	if err := witem.ValidateOptionalDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// Save from a COPY carrying the refreshed price/clock (mutate-after-commit).
	updated := *p
	updated.Price = price
	updated.CreateTime = now.Add(activationDelay())
	updated.ExpirationTime = now.Add(time.Duration(cms.AuctionListingDurationSec) * time.Second)

	if err := wdb.SaveAuctionReregister(s.UserId(), itemDiff, &updated); err != nil {
		rtutil.JsonSerr(c, classifyGuardError(packet.Id, serr.CodeAuctionSaveFailed))
		return
	}

	// Memory mirror, then re-index best-effort AFTER the commit (register overwrites the
	// previous hash/scores — an expired listing usually has no index entry anyway).
	witem.ApplyToInventory(s, itemDiff)
	*p = updated
	registerToIndex(c, p)

	out := &l2c.FAuctionReregister{
		Product:  wauction.ToProtoAuctionProduct(p),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	c.JSON(http.StatusOK, out)
}
