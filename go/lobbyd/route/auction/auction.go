// Package auction implements the marketplace (거래소) API routes: status, register,
// queryProducts, buy, cancel, receiveProceeds, reregister. Domain logic lives in
// world/wauction; persistence in wdb/auction.go. Ported from reference/old_uwo CashMarket.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalAuctionBackend.cs#LocalAuctionBackend — change both sides
package auction

import (
	"fs1/cms"
	"fs1/common/random"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wauction"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

// nowFn/activationDelayFn are test seams (mirror route/fleet's nowFn).
var nowFn = timeop.UnixSecNow
var gRng = random.NewLocked()
var activationDelayFn = defaultActivationDelay

// SetNowFn replaces the clock source. Only for tests — call RestoreNowFn in a
// defer immediately after SetNowFn.
func SetNowFn(fn func() time.Time) { nowFn = fn }

// RestoreNowFn resets the clock to the real timeop.UnixSecNow.
func RestoreNowFn() { nowFn = timeop.UnixSecNow }

// SetActivationDelayFn replaces the random activation-cooldown source (tests set a zero
// delay so a fresh listing is immediately visible/buyable). Only for tests — call
// RestoreActivationDelayFn in a defer immediately after.
func SetActivationDelayFn(fn func() time.Duration) { activationDelayFn = fn }

// RestoreActivationDelayFn resets the activation cooldown to the CMS-driven random delay.
func RestoreActivationDelayFn() { activationDelayFn = defaultActivationDelay }

// Route registers all auction API endpoints under the secure group.
func Route(secure *gin.RouterGroup) {
	secure.POST("/auction/status", handleStatus)
	secure.POST("/auction/register", handleRegister)
	secure.POST("/auction/queryProducts", handleQueryProducts)
	secure.POST("/auction/querySalePrices", handleQuerySalePrices)
	secure.POST("/auction/buy", handleBuy)
	secure.POST("/auction/cancel", handleCancel)
	secure.POST("/auction/receiveProceeds", handleReceiveProceeds)
	secure.POST("/auction/reregister", handleReregister)
}

// handleStatus loads the seller board (my LISTED/SOLD listings + DONE history within
// AuctionHistoryLimitDay) into the Store and returns it.
//
// Unlike the standard status pattern (load-once, then serve the cache), this RELOADS from
// the DB on every call: auctions is a GLOBAL table and OTHER users' buys flip my rows
// LISTED→SOLD while I am online, so a cached board goes stale through no action of my own.
// Every auction write API therefore also re-validates against the DB via its conditional
// statement (wdb/auction.go header) — the in-memory board is a working copy, not the
// authority.
func handleStatus(c *gin.Context) {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	cutoff := nowFn().Add(-time.Duration(cms.AuctionHistoryLimitDay) * 24 * time.Hour)
	board, err := wdb.LoadAuctionsBySeller(s.UserId(), cutoff)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeAuctionLoadFailed, err)
		return
	}
	s.Store().Auction = board

	out := &l2c.FAuctionStatus{
		Products: wauction.ToProtoMyProducts(board),
	}
	c.JSON(http.StatusOK, out)
}

// ensureBoard returns the loaded seller board, or writes CodeInvalidState (client must
// call /auction/status first — the standard nil-Store-field gate) and returns nil.
func ensureBoard(c *gin.Context, s *session.FSession) *genv.FAuctionBoard {
	board := s.Store().Auction
	if board == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return nil
	}
	return board
}

// classifyGuardError maps a Save* failure to a specific reason code by re-reading BOTH
// listing tables: the batch's conditional DELETE/UPDATE matching 0 rows is how a lost race
// surfaces (double-buy, cancel-vs-buy — wdb/auction.go header), so the rows' post-state
// tells the player what actually happened. An active row that still looks consistent means
// the failure was a genuine DB error → fallback.
func classifyGuardError(id cms.FAuctionProductId, fallback serr.ECodeType) serr.ECodeType {
	p, err := wdb.LoadAuction(id)
	if err != nil {
		return fallback
	}
	if p != nil {
		// Still active. A future claim-locked listing (bidder set) is mid-purchase — surface
		// as already-sold; otherwise the guard was not what failed → transient DB error.
		if p.BidderUserId != 0 {
			return serr.CodeAuctionAlreadySold
		}
		return fallback
	}
	sale, err := wdb.LoadAuctionSale(id)
	if err != nil {
		return fallback
	}
	if sale != nil {
		return serr.CodeAuctionAlreadySold // moved to the archive — a buy won the race
	}
	return serr.CodeAuctionNotFound // gone entirely — cancelled (deleted) in the race
}

// activationDelay is the random pre-visibility cooldown applied at register/reregister
// (via the activationDelayFn seam).
func activationDelay() time.Duration {
	return activationDelayFn()
}

// defaultActivationDelay: rand[AuctionActivationCooltimeSecMin, Max] seconds (defensive:
// a designer setting max < min collapses to min).
func defaultActivationDelay() time.Duration {
	minSec := int(cms.AuctionActivationCooltimeSecMin)
	maxSec := int(cms.AuctionActivationCooltimeSecMax)
	if maxSec < minSec {
		maxSec = minSec
	}
	return time.Duration(gRng.RangeInc(minSec, maxSec)) * time.Second
}

// removeFromIndex drops the listing from the Redis browse index, best-effort AFTER the
// MySQL commit: a failure only leaves a stale entry that self-heals on the next buy
// attempt or query (wauction/index.go consistency model).
func removeFromIndex(c *gin.Context, id cms.FAuctionProductId, serverId cms.FServerId,
	category cms.EAuctionCategory) {
	if err := wauction.IndexRemove(c, id, serverId, category); err != nil {
		zapper.Warn("Auction index remove failed", "Id", id, "Error", err)
	}
}

// registerToIndex upserts the listing into the Redis browse index, best-effort AFTER the
// MySQL commit: a failure only makes the listing invisible until the next index rebuild.
func registerToIndex(c *gin.Context, p *genv.FAuctionProduct) {
	if err := wauction.IndexRegister(c, p); err != nil {
		zapper.Warn("Auction index register failed", "Id", p.Id, "Error", err)
	}
}

// recordSalePrice folds a completed sale into the 시세 day bucket, best-effort AFTER the
// MySQL commit (same posture as the index writes — a lost data point of display-only
// stats, never a tx failure).
func recordSalePrice(c *gin.Context, p *genv.FAuctionProduct, now time.Time) {
	if err := wauction.RecordSalePrice(c, p, now); err != nil {
		zapper.Warn("Auction sale price record failed", "Id", p.Id, "Error", err)
	}
}
