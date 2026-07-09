//go:build integration

package integration

import (
	"context"
	"database/sql"
	"fmt"
	"sync"
	"testing"
	"time"

	_ "github.com/go-sql-driver/mysql"

	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/wredis"
	"fs1/integration/harness"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/world/wauction"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
)

// TestK1_Auction_EndToEnd is the auction (거래소) cross-process scenario suite: every route
// (status / register / queryProducts / buy / cancel / receiveProceeds / reregister), every
// player-reachable reject code, the cross-USER value flow, the two-table hot/cold row move,
// the Redis browse-index consistency + rebuild, the mail-borne delivery (including the
// full-warehouse case the design exists for), and the concurrent double-buy race — all through
// a real lobbyd process against the dev MySQL + Redis.
//
// The in-process suite (lobbyd/auction_test.go) covers the same routes with seams
// (SetActivationDelayFn) and the unique-item machinery (needs the ListableItemTypes gate
// extension, which a separate server PROCESS cannot receive — unique stays in-process-only by
// construction). This scenario instead embraces the REAL activation cooldown: a fresh listing
// is naturally NOT buyable/browsable (asserted as the activation case), and listings are made
// buyable by poking `auctions.create_dt` into the past + rebuilding the browse index — the
// exact state an activated listing reaches in production.
//
// Two harness realities shape the assertions:
//   - kaiju's auction handlers do NOT fold the response ItemDiff into the bot wallet, so every
//     value assert reads the RESPONSE ItemDiff (k1DeltaOf) or MySQL — never CountItem.
//   - InvalidParam / InvalidState are handle:close — the server EVICTS the session after such
//     a response. Every close-handle reject therefore fires from a DISPOSABLE bot as its last
//     call (k1ExpectCloseReject); the long-lived seller/buyer only ever receive toast rejects.
//
// Ordered t.Run subtests share ONE lobbyd + seller/buyer bots. Not parallel (GO_TEST_POLICY §5).
func TestK1_Auction_EndToEnd(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	if err := cms.Init("", "kr"); err != nil {
		t.Fatalf("cms.Init: %v", err)
	}
	if err := wredis.Init(&wredis.FConfig{Addr: "localhost:6379"}); err != nil {
		t.Fatalf("wredis.Init: %v", err)
	}
	defer wredis.Close()
	ctx := context.Background()

	goodsNo := k1FindGoodsItemNo(t)
	storageRow := k1FindStorageFacilityRow(t)

	// --- spawn ONE lobbyd (the auction routes are direct lobbyd endpoints). ---
	lobbydPort := harness.NextPort()
	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}
	h.Spawn("lobbyd", bins(h).Lobbyd,
		[]string{fmt.Sprintf("LD_USER_BINDADDR=:%d", lobbydPort), "LD_SQFLAKE_NODEID=1"},
		fmt.Sprintf("http://127.0.0.1:%d/health", lobbydPort), 20*time.Second)
	lobbydURL := fmt.Sprintf("http://127.0.0.1:%d", lobbydPort)

	// --- bots: seller + buyer both hold a PLACED storage (goods capacity) + gold. ---
	seller := k1BotWithStorage(t, lobbydURL, storageRow)
	defer harness.RemoveKaijuFromDb(t, seller)
	buyer := k1BotWithStorage(t, lobbydURL, storageRow)
	defer harness.RemoveKaijuFromDb(t, buyer)

	seller.CheatItem(goodsNo, 60)
	if err := seller.GetLastErr(); err != nil {
		t.Fatalf("cheat seller goods: %v", err)
	}
	seller.CheatItem(cms.ItemNoGold, 10_000_000)
	if err := seller.GetLastErr(); err != nil {
		t.Fatalf("cheat seller gold: %v", err)
	}
	buyer.CheatItem(cms.ItemNoGold, 10_000_000)
	if err := buyer.GetLastErr(); err != nil {
		t.Fatalf("cheat buyer gold: %v", err)
	}

	serverId := j1ReadUserServerId(t, seller.NumUserId())

	// Board load — the seller-side mutations require a prior /auction/status.
	seller.ReqAuctionStatus()
	if err := seller.GetLastErr(); err != nil {
		t.Fatalf("seller auction/status: %v", err)
	}

	// Listing ids threaded between the ordered subtests.
	var soldId, cheapId, dearId cms.FAuctionProductId
	const soldPrice, soldCount = int64(1000), int32(10)

	register := func(t *testing.T, price int64, count int32) cms.FAuctionProductId {
		t.Helper()
		seller.ReqAuctionRegister(cms.AuctionCategoryItem, goodsNo, 0, price, count)
		if err := seller.GetLastErr(); err != nil {
			t.Fatalf("register(price=%d count=%d): %v", price, count, err)
		}
		return seller.LastL2cPacket().(*l2c.FAuctionRegister).Product.Id
	}

	// ------------------------------------------------------------------
	t.Run("board gate: register without a prior status rejects InvalidState", func(t *testing.T) {
		k1ExpectCloseReject(t, lobbydURL, false, serr.CodeInvalidState, "no-board register",
			func(k *kaiju.FKaiju) {
				k.ReqAuctionRegister(cms.AuctionCategoryItem, goodsNo, 0, 100, 1)
			})
	})

	// ------------------------------------------------------------------
	t.Run("register: escrow+fee deltas, MySQL row shape, Redis index entry", func(t *testing.T) {
		soldId = register(t, soldPrice, soldCount)
		resp := seller.LastL2cPacket().(*l2c.FAuctionRegister)
		if resp.Product.State != cms.AuctionStateListed {
			t.Fatalf("state: want listed, got %v", resp.Product.State)
		}

		// Value deltas from the RESPONSE ItemDiff (kaiju does not fold auction diffs).
		if got := k1DeltaOf(resp.ItemDiff, goodsNo); got != -int64(soldCount) {
			t.Fatalf("escrow: want -%d goods, got %d", soldCount, got)
		}
		if fee := k1ListingFee(soldPrice); fee > 0 {
			if got := k1DeltaOf(resp.ItemDiff, cms.ItemNoGold); got != -fee {
				t.Fatalf("fee: want -%d gold, got %d", fee, got)
			}
		}

		// MySQL row shape (server scoping + the reserved claim lock start state).
		var rowServerId, bidder int64
		k1QueryRow(t, "SELECT server_id, bidder_user_id FROM auctions WHERE id = ?",
			[]any{int64(soldId)}, &rowServerId, &bidder)
		if rowServerId != int64(serverId) || bidder != 0 {
			t.Fatalf("row: server_id=%d (want %d) bidder=%d (want 0)", rowServerId, serverId, bidder)
		}

		// The browse-index product hash exists in REAL Redis (cross-process consistency).
		n, err := wredis.Client().Exists(ctx, fmt.Sprintf("auction:products:%d", uint64(soldId))).Result()
		if err != nil || n != 1 {
			t.Fatalf("index product hash missing: n=%d err=%v", n, err)
		}
	})

	// ------------------------------------------------------------------
	t.Run("register rejections (toast): price/gate/shortfall on the live seller", func(t *testing.T) {
		seller.ReqAuctionRegister(cms.AuctionCategoryItem, goodsNo, 0, 0, 1)
		if got := seller.GetLastSerr(); got != serr.CodeAuctionNotRegisterablePrice {
			t.Fatalf("price 0: want NotRegisterablePrice, got %v", got)
		}
		if maxPrice := int64(cms.AuctionPriceMax); maxPrice > 0 {
			seller.ReqAuctionRegister(cms.AuctionCategoryItem, goodsNo, 0, maxPrice+1, 1)
			if got := seller.GetLastSerr(); got != serr.CodeAuctionNotRegisterablePrice {
				t.Fatalf("over max: want NotRegisterablePrice, got %v", got)
			}
		}
		seller.ReqAuctionRegister(cms.AuctionCategoryItem, cms.ItemNoGold, 0, 100, 1)
		if got := seller.GetLastSerr(); got != serr.CodeAuctionCannotUse {
			t.Fatalf("money gate: want CannotUse, got %v", got)
		}
		seller.ReqAuctionRegister(cms.AuctionCategoryItem, goodsNo, 0, 100, 100000)
		if got := seller.GetLastSerr(); got != serr.CodeInsufficientItem {
			t.Fatalf("shortfall: want InsufficientItem, got %v", got)
		}
	})

	// ------------------------------------------------------------------
	t.Run("register rejections (close-handle): shape errors on disposable bots", func(t *testing.T) {
		k1ExpectCloseReject(t, lobbydURL, true, serr.CodeInvalidParam, "count 0",
			func(k *kaiju.FKaiju) {
				k.ReqAuctionRegister(cms.AuctionCategoryItem, goodsNo, 0, 100, 0)
			})
		k1ExpectCloseReject(t, lobbydURL, true, serr.CodeInvalidParam, "unknown product_no",
			func(k *kaiju.FKaiju) {
				k.ReqAuctionRegister(cms.AuctionCategoryItem, cms.FItemNo(99999999), 0, 100, 1)
			})
		k1ExpectCloseReject(t, lobbydURL, true, serr.CodeInvalidParam, "unique count 2",
			func(k *kaiju.FKaiju) {
				k.ReqAuctionRegister(cms.AuctionCategoryUnique, 0, 0, 100, 2)
			})
	})

	// ------------------------------------------------------------------
	t.Run("max listings cap: the (AuctionMaxListingsPerUser+1)-th register rejects", func(t *testing.T) {
		capN := int(cms.AuctionMaxListingsPerUser)
		if capN <= 0 || capN > 20 {
			t.Skipf("AuctionMaxListingsPerUser=%d out of testable range", capN)
		}
		// One listing exists (soldId); fill the remaining slots with 1-goods listings.
		var extras []cms.FAuctionProductId
		for i := 1; i < capN; i++ {
			extras = append(extras, register(t, 100, 1))
		}
		seller.ReqAuctionRegister(cms.AuctionCategoryItem, goodsNo, 0, 100, 1)
		if got := seller.GetLastSerr(); got != serr.CodeAuctionCannotRegisterMore {
			t.Fatalf("over cap: want CannotRegisterMore, got %v", got)
		}
		// Free the slots again (cancel is exercised for real later; here it is teardown).
		for _, id := range extras {
			seller.ReqAuctionCancel(id)
			if err := seller.GetLastErr(); err != nil {
				t.Fatalf("cap teardown cancel(%d): %v", id, err)
			}
		}
	})

	// ------------------------------------------------------------------
	t.Run("activation cooldown: fresh listing is neither buyable nor browsable", func(t *testing.T) {
		// The REAL random 5–20min cooldown applies — no seam in a separate process.
		buyer.ReqAuctionBuy(soldId)
		if got := buyer.GetLastSerr(); got != serr.CodeAuctionNotBuyableYet {
			t.Fatalf("pre-activation buy: want NotBuyableYet, got %v", got)
		}
		buyer.ReqAuctionQueryProducts(cms.AuctionCategoryItem, cms.AuctionSortPolicyRecent, 1)
		if err := buyer.GetLastErr(); err != nil {
			t.Fatalf("query: %v", err)
		}
		for _, p := range buyer.LastL2cPacket().(*l2c.FAuctionQueryProducts).Products {
			if p.Id == soldId {
				t.Fatalf("pre-activation listing %d visible in browse", soldId)
			}
		}
	})

	// ------------------------------------------------------------------
	t.Run("query: invalid params reject (close-handle, disposable bots)", func(t *testing.T) {
		k1ExpectCloseReject(t, lobbydURL, false, serr.CodeInvalidParam, "bad category",
			func(k *kaiju.FKaiju) {
				k.ReqAuctionQueryProducts(cms.EAuctionCategory(99), cms.AuctionSortPolicyRecent, 1)
			})
		k1ExpectCloseReject(t, lobbydURL, false, serr.CodeInvalidParam, "bad sort",
			func(k *kaiju.FKaiju) {
				k.ReqAuctionQueryProducts(cms.AuctionCategoryItem, cms.EAuctionSortPolicy(99), 1)
			})
		k1ExpectCloseReject(t, lobbydURL, false, serr.CodeInvalidParam, "page 0",
			func(k *kaiju.FKaiju) {
				k.ReqAuctionQueryProducts(cms.AuctionCategoryItem, cms.AuctionSortPolicyRecent, 0)
			})
	})

	// ------------------------------------------------------------------
	t.Run("index rebuild + sort orders after activation", func(t *testing.T) {
		// Two more listings with distinct unit prices: cheap (100/unit) vs dear (500/unit).
		cheapId = register(t, 300, 3)
		dearId = register(t, 500, 1)

		// Activate all three listings in MySQL, then flush the browse index — the stale
		// product hashes still carry the future activation, so visibility REQUIRES the
		// empty-ZSET → MySQL rebuild path (this is the rebuild test).
		for _, id := range []cms.FAuctionProductId{soldId, cheapId, dearId} {
			k1MakeBuyable(t, id)
		}
		k1FlushAuctionIndex(t, ctx, serverId)
		time.Sleep(6 * time.Second) // outlast the 5s per-(server,category) rebuild throttle

		myOrder := func(policy cms.EAuctionSortPolicy) []cms.FAuctionProductId {
			buyer.ReqAuctionQueryProducts(cms.AuctionCategoryItem, policy, 1)
			if err := buyer.GetLastErr(); err != nil {
				t.Fatalf("query(%v): %v", policy, err)
			}
			var ids []cms.FAuctionProductId
			for _, p := range buyer.LastL2cPacket().(*l2c.FAuctionQueryProducts).Products {
				if p.Id == soldId || p.Id == cheapId || p.Id == dearId {
					ids = append(ids, p.Id)
				}
			}
			return ids
		}

		// soldId: unit 100 (1000/10), cheapId: unit 100 (300/3), dearId: unit 500.
		low := myOrder(cms.AuctionSortPolicyPriceLow)
		if len(low) != 3 || low[len(low)-1] != dearId {
			t.Fatalf("price_low: want dear last, got %v", low)
		}
		high := myOrder(cms.AuctionSortPolicyPriceHigh)
		if len(high) != 3 || high[0] != dearId {
			t.Fatalf("price_high: want dear first, got %v", high)
		}
		recent := myOrder(cms.AuctionSortPolicyRecent)
		if len(recent) != 3 {
			t.Fatalf("recent: want all 3 visible, got %v", recent)
		}

		// Paging semantics on a partial page: everything fits page 1, page 2 is empty and
		// reports the last page (> 0); page 1 with room left reports its own number.
		buyer.ReqAuctionQueryProducts(cms.AuctionCategoryItem, cms.AuctionSortPolicyRecent, 1)
		resp := buyer.LastL2cPacket().(*l2c.FAuctionQueryProducts)
		if len(resp.Products) >= int(cms.AuctionProductsPerPage) {
			t.Skipf("dev DB holds a full page (%d listings) — paging asserts need a partial page", len(resp.Products))
		}
		if resp.LastPage != 1 {
			t.Fatalf("partial page 1: want LastPage 1, got %d", resp.LastPage)
		}
		buyer.ReqAuctionQueryProducts(cms.AuctionCategoryItem, cms.AuctionSortPolicyRecent, 2)
		resp2 := buyer.LastL2cPacket().(*l2c.FAuctionQueryProducts)
		if len(resp2.Products) != 0 || resp2.LastPage < 1 {
			t.Fatalf("past-end page: want empty + LastPage>=1, got %d items LastPage=%d",
				len(resp2.Products), resp2.LastPage)
		}
	})

	// ------------------------------------------------------------------
	t.Run("filter + seller name: product_nos narrows the browse; rows carry the nickname", func(t *testing.T) {
		// All three live listings are goodsNo: a goodsNo filter keeps them (rows homogeneous,
		// seller_name present)…
		buyer.ReqAuctionQueryProductsFiltered(
			cms.AuctionCategoryItem, cms.AuctionSortPolicyRecent, 1, []cms.FItemNo{goodsNo})
		if err := buyer.GetLastErr(); err != nil {
			t.Fatalf("filtered query: %v", err)
		}
		mine := 0
		for _, p := range buyer.LastL2cPacket().(*l2c.FAuctionQueryProducts).Products {
			if p.ProductNo != goodsNo {
				t.Fatalf("filter leak: product_no %v in a goodsNo-only query", p.ProductNo)
			}
			if p.Id == soldId || p.Id == cheapId || p.Id == dearId {
				mine++
				if p.SellerName == "" {
					t.Fatalf("browse row %d missing seller_name", p.Id)
				}
			}
		}
		if mine != 3 {
			t.Fatalf("goodsNo filter: want all 3 listings visible, got %d", mine)
		}

		// …and a filter for a DIFFERENT goods excludes every one of them.
		var otherGoods cms.FItemNo
		for _, row := range cms.ItemArr {
			if row.ItemType == cms.ItemTypeGoods && row.No != goodsNo {
				otherGoods = row.No
				break
			}
		}
		if otherGoods == 0 {
			t.Skipf("CMS holds a single goods row — cannot exercise the exclusion filter")
		}
		buyer.ReqAuctionQueryProductsFiltered(
			cms.AuctionCategoryItem, cms.AuctionSortPolicyRecent, 1, []cms.FItemNo{otherGoods})
		if err := buyer.GetLastErr(); err != nil {
			t.Fatalf("exclusion filtered query: %v", err)
		}
		for _, p := range buyer.LastL2cPacket().(*l2c.FAuctionQueryProducts).Products {
			if p.Id == soldId || p.Id == cheapId || p.Id == dearId {
				t.Fatalf("filter failed to exclude listing %d", p.Id)
			}
			if p.ProductNo != otherGoods {
				t.Fatalf("filter leak: product_no %v in an otherGoods-only query", p.ProductNo)
			}
		}

		// Over-cap filter list is a crafted packet → InvalidParam (close-handle, disposable).
		k1ExpectCloseReject(t, lobbydURL, false, serr.CodeInvalidParam, "filter over-cap",
			func(k *kaiju.FKaiju) {
				k.ReqAuctionQueryProductsFiltered(cms.AuctionCategoryItem,
					cms.AuctionSortPolicyRecent, 1,
					make([]cms.FItemNo, wauction.QueryProductNosMax+1))
			})
	})

	// ------------------------------------------------------------------
	t.Run("buy rejections: bogus id, no gold, claim lock, foreign server", func(t *testing.T) {
		buyer.ReqAuctionBuy(cms.FAuctionProductId(1))
		if got := buyer.GetLastSerr(); got != serr.CodeAuctionNotFound {
			t.Fatalf("bogus id: want NotFound, got %v", got)
		}

		// A pauper (storage-less is fine — the reject fires before any grant) cannot pay.
		// The target must cost MORE than a fresh account's default wallet (Gold 1000), so a
		// dedicated pricey listing serves this case — never cheapId/dearId (both affordable).
		priceyId := register(t, 100_000, 1)
		k1MakeBuyable(t, priceyId)
		pauper, err := harness.PrepareDevToPlay(lobbydURL)
		if err != nil {
			t.Fatalf("PrepareDevToPlay: %v", err)
		}
		defer harness.RemoveKaijuFromDb(t, pauper)
		pauper.ReqAuctionBuy(priceyId)
		if got := pauper.GetLastSerr(); got != serr.CodeInsufficientItem {
			t.Fatalf("no gold: want InsufficientItem, got %v", got)
		}
		seller.ReqAuctionCancel(priceyId) // free the slot again
		if err := seller.GetLastErr(); err != nil {
			t.Fatalf("pricey teardown cancel: %v", err)
		}

		// bidder_user_id ≠ 0 = the reserved claim lock (BINDING CONTRACT on
		// genv.FAuctionProduct) — surfaced as mid-purchase (AlreadySold); clearing it
		// releases the listing.
		k1Exec(t, "UPDATE auctions SET bidder_user_id = 424242 WHERE id = ?", int64(cheapId))
		buyer.ReqAuctionBuy(cheapId)
		if got := buyer.GetLastSerr(); got != serr.CodeAuctionAlreadySold {
			t.Fatalf("claim-locked: want AlreadySold, got %v", got)
		}
		k1Exec(t, "UPDATE auctions SET bidder_user_id = 0 WHERE id = ?", int64(cheapId))

		// A listing scoped to another server does not exist for this session.
		k1Exec(t, "UPDATE auctions SET server_id = server_id + 1 WHERE id = ?", int64(cheapId))
		buyer.ReqAuctionBuy(cheapId)
		if got := buyer.GetLastSerr(); got != serr.CodeAuctionNotFound {
			t.Fatalf("foreign server: want NotFound, got %v", got)
		}
		k1Exec(t, "UPDATE auctions SET server_id = server_id - 1 WHERE id = ?", int64(cheapId))
	})

	// ------------------------------------------------------------------
	t.Run("buy → mail delivery → hot/cold row move → seller board SOLD", func(t *testing.T) {
		buyer.ReqAuctionBuy(soldId)
		if err := buyer.GetLastErr(); err != nil {
			t.Fatalf("buy: %v", err)
		}
		resp := buyer.LastL2cPacket().(*l2c.FAuctionBuy)
		if resp.Product.State != cms.AuctionStateSold {
			t.Fatalf("state: want sold, got %v", resp.Product.State)
		}
		if resp.Mail.CmsId != cms.MailNoAuctionBuy {
			t.Fatalf("mail cms: want %v, got %v", cms.MailNoAuctionBuy, resp.Mail.CmsId)
		}
		if got := k1DeltaOf(resp.ItemDiff, cms.ItemNoGold); got != -soldPrice {
			t.Fatalf("price: want -%d gold, got %d", soldPrice, got)
		}
		if got := k1DeltaOf(resp.ItemDiff, goodsNo); got != 0 {
			t.Fatalf("goods must NOT arrive at buy time (mail-borne), delta %d", got)
		}

		// The hot/cold move in MySQL: active row gone, ONE archive row in state sold.
		var active, sold int64
		k1QueryRow(t, "SELECT COUNT(*) FROM auctions WHERE id = ?", []any{int64(soldId)}, &active)
		k1QueryRow(t, "SELECT COUNT(*) FROM auction_sales WHERE id = ? AND state = 1", []any{int64(soldId)}, &sold)
		if active != 0 || sold != 1 {
			t.Fatalf("row move: active=%d (want 0) sold=%d (want 1)", active, sold)
		}
		// The browse-index entry is removed on buy.
		if n, _ := wredis.Client().Exists(ctx, fmt.Sprintf("auction:products:%d", uint64(soldId))).Result(); n != 0 {
			t.Fatalf("index entry must be removed on buy")
		}

		// Mail receive is the acquisition point: the goods delta arrives HERE.
		buyer.ReqMailStatus()
		buyer.ReqMailReceive(resp.Mail.MailId)
		if err := buyer.GetLastErr(); err != nil {
			t.Fatalf("mail receive: %v", err)
		}
		mailResp := buyer.LastL2cPacket().(*l2c.FMailReceive)
		if got := k1DeltaOf(mailResp.ItemDiff, goodsNo); got != int64(soldCount) {
			t.Fatalf("delivery: want +%d goods, got %d", soldCount, got)
		}

		// Double buy of the archived listing → AlreadySold.
		buyer.ReqAuctionBuy(soldId)
		if got := buyer.GetLastSerr(); got != serr.CodeAuctionAlreadySold {
			t.Fatalf("re-buy: want AlreadySold, got %v", got)
		}

		// The seller's next status reload shows the listing SOLD.
		seller.ReqAuctionStatus()
		var soldSeen bool
		for _, p := range seller.LastL2cPacket().(*l2c.FAuctionStatus).Products {
			if p.Id == soldId && p.State == cms.AuctionStateSold {
				soldSeen = true
			}
		}
		if !soldSeen {
			t.Fatalf("seller board lacks SOLD listing %d", soldId)
		}
	})

	// ------------------------------------------------------------------
	t.Run("querySalePrices: the buy recorded today's unit price", func(t *testing.T) {
		// The harness wiped auction:* at start and soldId is the ONLY completed sale so far,
		// so the stats are exactly one record at ceil(soldPrice/soldCount).
		unit := (soldPrice + int64(soldCount) - 1) / int64(soldCount)
		buyer.ReqAuctionQuerySalePrices(cms.AuctionCategoryItem, goodsNo)
		if err := buyer.GetLastErr(); err != nil {
			t.Fatalf("querySalePrices: %v", err)
		}
		stats := buyer.LastL2cPacket().(*l2c.FAuctionQuerySalePrices)
		if stats.Count != 1 || int64(stats.Min) != unit ||
			int64(stats.Avg) != unit || int64(stats.Max) != unit {
			t.Fatalf("stats: want count 1 min/avg/max %d, got %+v", unit, stats)
		}
		if len(stats.DailyAvgs) != 1 || int64(stats.DailyAvgs[0]) != unit {
			t.Fatalf("daily series: want [%d], got %v", unit, stats.DailyAvgs)
		}

		// A never-sold product answers all-zero.
		var virginGoods cms.FItemNo
		for _, row := range cms.ItemArr {
			if row.ItemType == cms.ItemTypeGoods && row.No != goodsNo {
				virginGoods = row.No
				break
			}
		}
		if virginGoods != 0 {
			buyer.ReqAuctionQuerySalePrices(cms.AuctionCategoryItem, virginGoods)
			if err := buyer.GetLastErr(); err != nil {
				t.Fatalf("virgin querySalePrices: %v", err)
			}
			empty := buyer.LastL2cPacket().(*l2c.FAuctionQuerySalePrices)
			if empty.Count != 0 || empty.Min != 0 || empty.Avg != 0 || empty.Max != 0 ||
				len(empty.DailyAvgs) != 0 {
				t.Fatalf("virgin stats not zero: %+v", empty)
			}
		}
	})

	// ------------------------------------------------------------------
	t.Run("receiveProceeds: dedupe/multi + rejections + settlement", func(t *testing.T) {
		// Sell dearId too, so the seller settles TWO sales in one call.
		buyer.ReqAuctionBuy(dearId)
		if err := buyer.GetLastErr(); err != nil {
			t.Fatalf("buy dear: %v", err)
		}
		seller.ReqAuctionStatus() // reload the board (both sales visible)

		// Rejections: empty ids (close-handle → disposable bot); a LISTED id; a foreign collector.
		k1ExpectCloseReject(t, lobbydURL, true, serr.CodeInvalidParam, "empty ids",
			func(k *kaiju.FKaiju) { k.ReqAuctionReceiveProceeds(nil) })
		// A still-LISTED id has no archive row — the settlement validates against
		// auction_sales (the board goes stale exactly on this path), so it is NotFound
		// (NotSold is reserved for an archived-but-already-DONE row: the re-collect case).
		seller.ReqAuctionReceiveProceeds([]cms.FAuctionProductId{cheapId})
		if got := seller.GetLastSerr(); got != serr.CodeAuctionNotFound {
			t.Fatalf("listed id: want NotFound, got %v", got)
		}
		buyer.ReqAuctionStatus() // the buyer's own (empty) board
		buyer.ReqAuctionReceiveProceeds([]cms.FAuctionProductId{soldId})
		if got := buyer.GetLastSerr(); got != serr.CodeAuctionNotFound {
			t.Fatalf("foreign sale: want NotFound, got %v", got)
		}

		// Settlement of BOTH sales in one call, with a duplicated id (deduped server-side).
		want := (soldPrice - k1SaleCommission(soldPrice)) + (500 - k1SaleCommission(500))
		seller.ReqAuctionReceiveProceeds([]cms.FAuctionProductId{soldId, dearId, soldId})
		if err := seller.GetLastErr(); err != nil {
			t.Fatalf("receiveProceeds: %v", err)
		}
		recvResp := seller.LastL2cPacket().(*l2c.FAuctionReceiveProceeds)
		if got := k1DeltaOf(recvResp.ItemDiff, cms.ItemNoGold); got != want {
			t.Fatalf("proceeds: want +%d gold, got %d", want, got)
		}
		var done int64
		k1QueryRow(t, "SELECT COUNT(*) FROM auction_sales WHERE id IN (?, ?) AND state = 2",
			[]any{int64(soldId), int64(dearId)}, &done)
		if done != 2 {
			t.Fatalf("DONE rows: want 2, got %d", done)
		}

		// Double collect → NotSold.
		seller.ReqAuctionReceiveProceeds([]cms.FAuctionProductId{soldId})
		if got := seller.GetLastSerr(); got != serr.CodeAuctionNotSold {
			t.Fatalf("re-collect: want NotSold, got %v", got)
		}
	})

	// ------------------------------------------------------------------
	t.Run("cancel: escrow-return mail + row delete + rejections", func(t *testing.T) {
		// A foreign canceller never sees the listing. Cancel is board-gated, so the buyer
		// loads its OWN board first (without it the reject would be the session-evicting
		// InvalidState and every later buyer call would 401).
		buyer.ReqAuctionStatus()
		if err := buyer.GetLastErr(); err != nil {
			t.Fatalf("buyer auction/status: %v", err)
		}
		buyer.ReqAuctionCancel(cheapId)
		if got := buyer.GetLastSerr(); got != serr.CodeAuctionNotFound {
			t.Fatalf("foreign cancel: want NotFound, got %v", got)
		}
		// Cancelling an archived (sold) listing → AlreadySold.
		seller.ReqAuctionCancel(soldId)
		if got := seller.GetLastSerr(); got != serr.CodeAuctionAlreadySold {
			t.Fatalf("cancel sold: want AlreadySold, got %v", got)
		}

		seller.ReqAuctionCancel(cheapId)
		if err := seller.GetLastErr(); err != nil {
			t.Fatalf("cancel: %v", err)
		}
		resp := seller.LastL2cPacket().(*l2c.FAuctionCancel)
		if resp.Mail.CmsId != cms.MailNoAuctionCancel {
			t.Fatalf("cancel mail cms: want %v, got %v", cms.MailNoAuctionCancel, resp.Mail.CmsId)
		}
		seller.ReqMailStatus()
		seller.ReqMailReceive(resp.Mail.MailId)
		if err := seller.GetLastErr(); err != nil {
			t.Fatalf("cancel mail receive: %v", err)
		}
		mailResp := seller.LastL2cPacket().(*l2c.FMailReceive)
		if got := k1DeltaOf(mailResp.ItemDiff, goodsNo); got != 3 {
			t.Fatalf("escrow return: want +3 goods, got %d", got)
		}

		var active int64
		k1QueryRow(t, "SELECT COUNT(*) FROM auctions WHERE id = ?", []any{int64(cheapId)}, &active)
		if active != 0 {
			t.Fatalf("cancelled row must be deleted")
		}
		seller.ReqAuctionCancel(cheapId)
		if got := seller.GetLastSerr(); got != serr.CodeAuctionNotFound {
			t.Fatalf("re-cancel: want NotFound, got %v", got)
		}
	})

	// ------------------------------------------------------------------
	t.Run("reregister: rejections + expiry refresh + fee + buyable again", func(t *testing.T) {
		id := register(t, 1000, 2)

		seller.ReqAuctionReregister(id, 2000)
		if got := seller.GetLastSerr(); got != serr.CodeAuctionNotExpired {
			t.Fatalf("active reregister: want NotExpired, got %v", got)
		}
		seller.ReqAuctionReregister(cms.FAuctionProductId(1), 2000)
		if got := seller.GetLastSerr(); got != serr.CodeAuctionNotFound {
			t.Fatalf("bogus reregister: want NotFound, got %v", got)
		}

		// Expire it; expired-buy is also asserted here (the buyer sees Expired, not a sale).
		k1Exec(t, "UPDATE auctions SET create_dt = DATE_SUB(NOW(), INTERVAL 2 HOUR), "+
			"expiration_dt = DATE_SUB(NOW(), INTERVAL 1 HOUR) WHERE id = ?", int64(id))
		buyer.ReqAuctionBuy(id)
		if got := buyer.GetLastSerr(); got != serr.CodeAuctionExpired {
			t.Fatalf("expired buy: want Expired, got %v", got)
		}

		seller.ReqAuctionStatus() // reload — the route validates expiry from the board
		seller.ReqAuctionReregister(id, 0)
		if got := seller.GetLastSerr(); got != serr.CodeAuctionNotRegisterablePrice {
			t.Fatalf("reregister price 0: want NotRegisterablePrice, got %v", got)
		}

		seller.ReqAuctionReregister(id, 2000)
		if err := seller.GetLastErr(); err != nil {
			t.Fatalf("reregister: %v", err)
		}
		resp := seller.LastL2cPacket().(*l2c.FAuctionReregister)
		if resp.Product.Price != 2000 || resp.Product.State != cms.AuctionStateListed {
			t.Fatalf("bad reregistered product: %+v", resp.Product)
		}
		if int64(resp.Product.ExpirationTimeUnixSec) <= time.Now().Unix() {
			t.Fatalf("expiry not refreshed: %d", resp.Product.ExpirationTimeUnixSec)
		}
		if fee := k1ListingFee(2000); fee > 0 {
			if got := k1DeltaOf(resp.ItemDiff, cms.ItemNoGold); got != -fee {
				t.Fatalf("reregister fee: want -%d, got %d", fee, got)
			}
		}

		// The relisted listing becomes buyable again once activated (create_dt poke).
		k1MakeBuyable(t, id)
		buyer.ReqAuctionBuy(id)
		if err := buyer.GetLastErr(); err != nil {
			t.Fatalf("post-reregister buy: %v", err)
		}
		// Leave the sale uncollected — teardown cleans by seller_user_id.
	})

	// ------------------------------------------------------------------
	t.Run("concurrent double-buy race: exactly one winner, loser unharmed", func(t *testing.T) {
		id := register(t, 1000, 5)
		k1MakeBuyable(t, id)

		racerA, err := harness.PrepareDevToPlay(lobbydURL)
		if err != nil {
			t.Fatalf("racerA: %v", err)
		}
		defer harness.RemoveKaijuFromDb(t, racerA)
		racerB, err := harness.PrepareDevToPlay(lobbydURL)
		if err != nil {
			t.Fatalf("racerB: %v", err)
		}
		defer harness.RemoveKaijuFromDb(t, racerB)
		racerA.CheatItem(cms.ItemNoGold, 1_000_000)
		racerB.CheatItem(cms.ItemNoGold, 1_000_000)

		var wg sync.WaitGroup
		start := make(chan struct{})
		for _, r := range []*kaiju.FKaiju{racerA, racerB} {
			wg.Add(1)
			go func(k *kaiju.FKaiju) {
				defer wg.Done()
				<-start
				k.ReqAuctionBuy(id)
			}(r)
		}
		close(start)
		wg.Wait()

		okA, okB := racerA.GetLastErr() == nil, racerB.GetLastErr() == nil
		if okA == okB {
			t.Fatalf("race: want exactly one winner, got A=%v B=%v (serrA=%v serrB=%v)",
				okA, okB, racerA.GetLastSerr(), racerB.GetLastSerr())
		}
		winner, loser := racerA, racerB
		if okB {
			winner, loser = racerB, racerA
		}
		if got := loser.GetLastSerr(); got != serr.CodeAuctionAlreadySold {
			t.Fatalf("loser: want AlreadySold, got %v", got)
		}
		if got := k1DeltaOf(winner.LastL2cPacket().(*l2c.FAuctionBuy).ItemDiff, cms.ItemNoGold); got != -1000 {
			t.Fatalf("winner gold: want -1000, got %d", got)
		}

		// MySQL agrees: no active row, exactly ONE archive row, buyer = the winner.
		var active, sales, buyerId int64
		k1QueryRow(t, "SELECT COUNT(*) FROM auctions WHERE id = ?", []any{int64(id)}, &active)
		k1QueryRow(t, "SELECT COUNT(*) FROM auction_sales WHERE id = ?", []any{int64(id)}, &sales)
		k1QueryRow(t, "SELECT buyer_user_id FROM auction_sales WHERE id = ?", []any{int64(id)}, &buyerId)
		if active != 0 || sales != 1 || buyerId != int64(winner.NumUserId()) {
			t.Fatalf("race rows: active=%d sales=%d buyer=%d (winner=%d)",
				active, sales, buyerId, winner.NumUserId())
		}
	})

	// ------------------------------------------------------------------
	t.Run("full-warehouse buyer: buy succeeds, receive gates, mail survives", func(t *testing.T) {
		id := register(t, 500, 5)
		k1MakeBuyable(t, id)

		// A fresh hoarder filled to EXACT capacity (its cheat grants are the only goods it
		// holds, so the owned amount is known without CountItem).
		hoarder := k1BotWithStorage(t, lobbydURL, storageRow)
		defer harness.RemoveKaijuFromDb(t, hoarder)
		hoarder.CheatItem(goodsNo, k1StorageCapacity(t))
		if err := hoarder.GetLastErr(); err != nil {
			t.Fatalf("fill to capacity: %v", err)
		}
		hoarder.CheatItem(cms.ItemNoGold, 1_000_000)
		if err := hoarder.GetLastErr(); err != nil {
			t.Fatalf("hoarder gold: %v", err)
		}

		hoarder.ReqAuctionBuy(id) // a full warehouse never blocks the PURCHASE (mail-borne)
		if err := hoarder.GetLastErr(); err != nil {
			t.Fatalf("full-warehouse buy: %v", err)
		}
		mailId := hoarder.LastL2cPacket().(*l2c.FAuctionBuy).Mail.MailId

		hoarder.ReqMailStatus()
		hoarder.ReqMailReceive(mailId)
		if got := hoarder.GetLastSerr(); got != serr.CodeStorageCapacityExceeded {
			t.Fatalf("over-cap receive: want StorageCapacityExceeded, got %v", got)
		}

		// The mail HOLDS the product: free space, then the same mail claims fine.
		hoarder.ReqItemLoadCargo(k1FirstFleetIdx(t), goodsNo, 10)
		if err := hoarder.GetLastErr(); err != nil {
			t.Fatalf("free space via cargo load: %v", err)
		}
		hoarder.ReqMailReceive(mailId)
		if err := hoarder.GetLastErr(); err != nil {
			t.Fatalf("post-free receive: %v", err)
		}
	})
}

// ---------------------------------------------------------------------------
// helpers (k1-local; direct MySQL pokes follow the db_helper_test.go pattern)
// ---------------------------------------------------------------------------

const k1Dsn = "root:sq123$@tcp(localhost:3306)/fs1_game?parseTime=true&loc=Local&clientFoundRows=true&timeout=2s"

func k1Db(t *testing.T) *sql.DB {
	t.Helper()
	db, err := sql.Open("mysql", k1Dsn)
	if err != nil {
		t.Fatalf("sql.Open: %v", err)
	}
	return db
}

func k1Exec(t *testing.T, query string, args ...any) {
	t.Helper()
	db := k1Db(t)
	defer db.Close()
	if _, err := db.Exec(query, args...); err != nil {
		t.Fatalf("exec %q: %v", query, err)
	}
}

func k1QueryRow(t *testing.T, query string, args []any, dest ...any) {
	t.Helper()
	db := k1Db(t)
	defer db.Close()
	if err := db.QueryRow(query, args...).Scan(dest...); err != nil {
		t.Fatalf("query %q: %v", query, err)
	}
}

// k1DeltaOf sums the signed delta of itemNo inside a response ItemDiff array (kaiju does not
// fold auction/mail ItemDiffs into its wallet, so responses are the value source of truth).
func k1DeltaOf(items []co.FItem, no cms.FItemNo) int64 {
	var sum int64
	for _, it := range items {
		if it.No == no {
			sum += int64(it.Amount)
		}
	}
	return sum
}

// k1ExpectCloseReject fires ONE close-handle (InvalidParam/InvalidState) reject from a
// DISPOSABLE bot and asserts the response code. Such a response EVICTS the session server-side
// (handle:close), so it must be a bot's terminal call — never fired from the long-lived
// seller/buyer. needBoard runs /auction/status first (toast-free) for routes behind the
// board gate.
func k1ExpectCloseReject(t *testing.T, lobbydURL string, needBoard bool,
	want serr.ECodeType, label string, fire func(k *kaiju.FKaiju)) {
	t.Helper()
	k, err := harness.PrepareDevToPlay(lobbydURL)
	if err != nil {
		t.Fatalf("%s: PrepareDevToPlay: %v", label, err)
	}
	defer harness.RemoveKaijuFromDb(t, k)
	if needBoard {
		k.ReqAuctionStatus()
		if err := k.GetLastErr(); err != nil {
			t.Fatalf("%s: auction/status: %v", label, err)
		}
	}
	fire(k)
	if got := k.GetLastSerr(); got != want {
		t.Fatalf("%s: want %v, got %v", label, want, got)
	}
}

// k1MakeBuyable moves a listing's activation instant into the past — the state an activated
// listing reaches in production (the separate lobbyd process offers no delay seam). Browse
// visibility additionally needs the index rebuilt (the registered hash carries the original
// activation) — buy-only callers skip that; k1FlushAuctionIndex handles it for query tests.
func k1MakeBuyable(t *testing.T, id cms.FAuctionProductId) {
	t.Helper()
	k1Exec(t, "UPDATE auctions SET create_dt = DATE_SUB(NOW(), INTERVAL 5 MINUTE) WHERE id = ?",
		int64(id))
}

// k1FlushAuctionIndex deletes the server's item-category browse index (scores + every product
// hash) so the next query rebuilds from MySQL (after the 5s throttle window).
func k1FlushAuctionIndex(t *testing.T, ctx context.Context, serverId cms.FServerId) {
	t.Helper()
	keys := []string{
		fmt.Sprintf("auction:scores:%d:%d:recent", uint32(serverId), uint8(cms.AuctionCategoryItem)),
		fmt.Sprintf("auction:scores:%d:%d:price", uint32(serverId), uint8(cms.AuctionCategoryItem)),
	}
	var cursor uint64
	for {
		batch, next, err := wredis.Client().Scan(ctx, cursor, "auction:products:*", 100).Result()
		if err != nil {
			t.Fatalf("scan auction products: %v", err)
		}
		keys = append(keys, batch...)
		cursor = next
		if cursor == 0 {
			break
		}
	}
	if err := wredis.Client().Del(ctx, keys...).Err(); err != nil {
		t.Fatalf("flush auction index: %v", err)
	}
}

func k1FindGoodsItemNo(t *testing.T) cms.FItemNo {
	t.Helper()
	for _, row := range cms.ItemArr {
		if row.ItemType == cms.ItemTypeGoods {
			return row.No
		}
	}
	t.Skip("no goods-type item in CMS")
	return 0
}

func k1FindStorageFacilityRow(t *testing.T) *cms.FFacilityRow {
	t.Helper()
	for _, row := range cms.FacilityArr {
		if row.FacilityType == cms.FacilityTypeStorage {
			return row
		}
	}
	t.Skip("no storage facility in CMS")
	return nil
}

func k1StorageCapacity(t *testing.T) int {
	t.Helper()
	row, ok := cms.StorageLevel[1]
	if !ok || row.Capacity <= 0 {
		t.Skip("no level-1 StorageLevel row in CMS")
	}
	return int(row.Capacity)
}

func k1FirstFleetIdx(t *testing.T) cms.FDefaultFleetNo {
	t.Helper()
	if len(cms.DefaultFleetArr) == 0 {
		t.Skip("no DefaultFleet rows in CMS")
	}
	return cms.DefaultFleetArr[0].No
}

// k1ListingFee / k1SaleCommission mirror wauction's permil-ceil formulas from the CMS consts.
// Local copies (not wauction imports) so the test asserts the CONTRACT, not the implementation.
func k1ListingFee(price int64) int64 {
	return k1PermilCeil(price, int64(cms.AuctionListingFeePermil))
}

func k1SaleCommission(price int64) int64 {
	return k1PermilCeil(price, int64(cms.AuctionSaleCommissionPermil))
}

func k1PermilCeil(price, permil int64) int64 {
	if permil <= 0 {
		return 0
	}
	return (price*permil + 999) / 1000
}

// k1BotWithStorage boots a bot that can HOLD goods: standard boot, then CHEAT-grant the
// storage facility's own item (a facility-TYPE grant routes into the facilities table and is
// NOT goods-capacity gated — the chicken-and-egg a material-based buy cannot escape on a
// zero-capacity fresh account: the build material is itself a capacity-gated goods, the
// session inventory loads AT LOGIN, and a re-login serves the account-store cache, so
// DB-seeded materials are never visible) and PLACE it through the real facility/move route.
// The integration counterpart of the in-process dockedBotWithStorage.
func k1BotWithStorage(t *testing.T, baseURL string, storageRow *cms.FFacilityRow) *kaiju.FKaiju {
	t.Helper()
	if storageRow.ItemNoRow == nil {
		t.Skip("storage facility has no backing item row in CMS")
	}

	k, err := harness.PrepareDevToPlay(baseURL)
	if err != nil {
		t.Fatalf("PrepareDevToPlay: %v", err)
	}

	k.CheatItem(storageRow.ItemNoRow.No, 1)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("cheat storage facility item: %v", err)
	}
	k.ReqFacilityStatus()
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("facility/status: %v", err)
	}
	var storageId cms.FFacilityId
	for _, f := range k.GetFacility().MapByFacilityNo[storageRow.No] {
		storageId = f.Id
	}
	if storageId == 0 {
		t.Fatalf("cheat grant produced no storage facility (no=%d)", storageRow.No)
	}
	k.ReqFacilityMove(storageId, 5, 5, 0)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("facility/move storage: %v", err)
	}
	return k
}
