package genv

import (
	"fs1/cms"
	"time"
)

// FAuctionProduct is one marketplace listing — the unified in-memory model over the TWO
// listing tables (the uwo-style hot/cold split):
//
//	auctions       — ACTIVE listings only (state == listed, expired-uncollected included).
//	                 Structurally BOUNDED: ≤ users × AuctionMaxListingsPerUser rows, because
//	                 a sale MOVES the row out in the buy transaction itself (no sweep needed).
//	auction_sales  — the sale archive (state == sold → done). Grows with trade volume but is
//	                 COLD: only per-seller point lookups (board history / receiveProceeds)
//	                 ever read it; browse/rebuild/guards never touch it.
//
// Both tables are GLOBAL (PK = listing id, not (user_id, id)) — a marketplace is browsed
// across users, so per-user memory holds only the seller's own listings (FAuctionBoard);
// the browse surface is served from the Redis ZSET index with MySQL as source of truth.
// Three-layer naming: DB column = _dt, Go struct = XxxTime, Proto = _unix_sec.
type FAuctionProduct struct {
	Id cms.FAuctionProductId
	// ServerId is the WORLD scope: the marketplace is per server (월드별 거래소 — the
	// reference expressed this via a per-world uwo_world DB; FS1's single shared MySQL
	// expresses it as a column, mirroring the Redis `{serverId}` key convention). Every
	// browse/register path filters on it; listings never cross servers.
	ServerId cms.FServerId
	// State also encodes WHICH table the row lives in: listed = `auctions`,
	// sold/done = `auction_sales`. cancel deletes the active row (no archive trace).
	State        cms.EAuctionState
	SellerUserId cms.FUserId
	// SellerName is the seller's nickname DENORMALIZED at register time (the browse surface
	// is Redis-served, so a query-time nicknames join is not available there). A later
	// nickname change does NOT update existing listings — display-only staleness, accepted.
	// Archive rows (`auction_sales` — always the viewer's OWN sales) have no column and
	// carry "" here.
	SellerName  string
	BuyerUserId cms.FUserId // 0 until sold
	// BidderUserId is a RESERVED purchase-claim lock (0 = unlocked). The current flow never
	// SETS it — each operation is one MySQL tx and the conditional DELETE/UPDATE on the
	// active row is the whole race guard — but a FUTURE flow that must span multiple
	// transactions (an irreversible external payment API mid-buy, or a split world RDB) must
	// claim the listing here BEFORE its non-rollbackable step, exactly like the reference's
	// bidderUserId. Today's write guards already RESPECT the lock (`AND bidder_user_id = 0`
	// on buy/cancel/reregister), so introducing a locker later cannot race current code.
	//
	// BINDING CONTRACT for that future locker — a bare claim is NOT enough:
	//  1. Claim expiry: the claim MUST carry a timestamp + TTL (new column or guard clause
	//     `bidder_user_id = 0 OR bidder_claim_dt < now-ttl`) so a locker that crashes
	//     mid-flow auto-releases. Without it a hung external payment freezes the listing
	//     FOREVER — nobody can buy it, the seller cannot cancel/reregister it, and the
	//     escrow is lost.
	//  2. Failure clears: EVERY payment-failure branch must compensate by clearing the claim
	//     (the reference had pwAuctionProductUpdateBidderUserIdToNull on each branch).
	//  3. Browse policy: decide whether claimed listings are hidden from the Redis index or
	//     left visible (today they would stay browsable and every buy just fails the guard).
	BidderUserId    cms.FUserId
	ProductCategory cms.EAuctionCategory
	ProductNo       cms.FItemNo
	Price           int64     // listing TOTAL price in Gold for the whole stack (not per-unit)
	Count           int32     // stack count; unique items are always 1
	Extra           string    // unique-item state (Lv/Opt) JSON; empty for stackable listings
	CreateTime      time.Time // DB: create_dt — ACTIVATION time (= register time + random cooldown); hidden/unbuyable before this
	ExpirationTime  time.Time // DB: expiration_dt
	TransactionTime time.Time // DB: transaction_dt; zero = not sold yet
}

// FAuctionBoard is the session user's auction view: their OWN listings only (mirror of the
// reference userAuction.myProducts). Lazy-loaded by auction/status; every auction write API
// mirrors its DB change here before responding (API Coding Flow step 5).
type FAuctionBoard struct {
	MyProducts map[cms.FAuctionProductId]*FAuctionProduct
}

func NewAuctionBoard() *FAuctionBoard {
	return &FAuctionBoard{
		MyProducts: map[cms.FAuctionProductId]*FAuctionProduct{},
	}
}
