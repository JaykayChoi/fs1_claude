package main

// 거래소(auction) API 테스트 — register / status / queryProducts / buy / cancel /
// receiveProceeds / reregister + 동시구매 가드 + 자기구매 차단 + unique 라운드트립.
// 패턴: prepareDevToPlay + defer removeKaijuFromDb (GO_TEST_POLICY §1), 에러코드는
// k.GetLastSerr(), 응답 패킷은 k.LastL2cPacket().(*l2c.FAuctionXxx).
//
// 활성화 쿨타임(AuctionActivationCooltimeSec 5~20분)은 buy/query 를 막으므로 해당
// 테스트는 auction.SetActivationDelayFn 시임으로 0 을 주입한다.

import (
	"context"
	"testing"
	"time"

	"fs1/cms"
	"fs1/common/color"
	"fs1/common/timeop"
	"fs1/common/wredis"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/auction"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wauction"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"

	"fs1/botm/kaiju"
)

// auctionSeller boots a bot with a placed storage (fresh accounts have ZERO goods
// capacity — the storage gate would reject the cheat grant), goods + gold, and a loaded
// auction board (the register/cancel/reregister routes require a prior /auction/status).
func auctionSeller(t *testing.T) (*kaiju.FKaiju, cms.FItemNo) {
	t.Helper()

	k, _ := dockedBotWithStorage(t)

	goodsNo := findGoodsItemNos(t, 1)[0]
	// 20 fits a level-1 storage (the cargo suite loads 20 into the same setup).
	k.CheatItem(goodsNo, 20)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat goods failed: %v"), k.GetLastErr())
	}
	k.CheatItem(cms.ItemNoGold, 1_000_000)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat gold failed: %v"), k.GetLastErr())
	}

	k.ReqAuctionStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("auction status failed: %v"), k.GetLastErr())
	}
	return k, goodsNo
}

// registerListing lists count× goodsNo at price and returns the created product.
func registerListing(t *testing.T, k *kaiju.FKaiju, goodsNo cms.FItemNo,
	price int64, count int32) co.FAuctionProduct {
	t.Helper()

	k.ReqAuctionRegister(cms.AuctionCategoryItem, goodsNo, 0, price, count)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("register failed: %v"), k.GetLastErr())
	}
	return k.LastL2cPacket().(*l2c.FAuctionRegister).Product
}

// itemDeltaOf returns the signed delta of itemNo inside an ItemDiff response array.
func itemDeltaOf(items []co.FItem, no cms.FItemNo) int64 {
	var sum int64
	for _, it := range items {
		if it.No == no {
			sum += int64(it.Amount)
		}
	}
	return sum
}

func TestAuctionRegisterAndStatus(t *testing.T) {
	k, goodsNo := auctionSeller(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	const price, count = int64(1000), int32(10)
	product := registerListing(t, k, goodsNo, price, count)

	if product.State != cms.AuctionStateListed || product.Price != cms.FI64Id(price) ||
		product.Count != count || product.ProductNo != goodsNo {
		t.Fatalf(color.Red("bad product snapshot: %+v"), product)
	}

	resp := k.LastL2cPacket().(*l2c.FAuctionRegister)
	if got := itemDeltaOf(resp.ItemDiff, goodsNo); got != -int64(count) {
		t.Fatalf(color.Red("escrow delta: want %d, got %d"), -count, got)
	}
	if fee := wauction.ListingFee(price); fee > 0 {
		if got := itemDeltaOf(resp.ItemDiff, cms.ItemNoGold); got != -fee {
			t.Fatalf(color.Red("fee delta: want %d, got %d"), -fee, got)
		}
	}

	// The board reloads from DB on every status call and must show the new listing.
	k.ReqAuctionStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("status failed: %v"), k.GetLastErr())
	}
	status := k.LastL2cPacket().(*l2c.FAuctionStatus)
	found := false
	for _, p := range status.Products {
		if p.Id == product.Id && p.State == cms.AuctionStateListed {
			found = true
		}
	}
	if !found {
		t.Fatalf(color.Red("registered listing missing from status: %d"), product.Id)
	}
}

func TestAuctionRegisterRejections(t *testing.T) {
	k, goodsNo := auctionSeller(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// Price below the absolute floor (0 is never registerable).
	k.ReqAuctionRegister(cms.AuctionCategoryItem, goodsNo, 0, 0, 1)
	if k.GetLastSerr() != serr.CodeAuctionNotRegisterablePrice {
		t.Fatalf(color.Red("zero price: want NotRegisterablePrice, got %v"), k.GetLastSerr())
	}

	// Price above AuctionPriceMax (skip when the designer disabled the upper bound).
	if maxPrice := int64(cms.AuctionPriceMax); maxPrice > 0 {
		k.ReqAuctionRegister(cms.AuctionCategoryItem, goodsNo, 0, maxPrice+1, 1)
		if k.GetLastSerr() != serr.CodeAuctionNotRegisterablePrice {
			t.Fatalf(color.Red("over max: want NotRegisterablePrice, got %v"), k.GetLastSerr())
		}
	}

	// Itemtype gate: Money (gold) is not in wauction.ListableItemTypes.
	k.ReqAuctionRegister(cms.AuctionCategoryItem, cms.ItemNoGold, 0, 100, 1)
	if k.GetLastSerr() != serr.CodeAuctionCannotUse {
		t.Fatalf(color.Red("money listing: want CannotUse, got %v"), k.GetLastSerr())
	}

	// Escrow shortfall: more than the warehouse holds.
	k.ReqAuctionRegister(cms.AuctionCategoryItem, goodsNo, 0, 100, 100000)
	if k.GetLastSerr() != serr.CodeInsufficientItem {
		t.Fatalf(color.Red("shortfall: want InsufficientItem, got %v"), k.GetLastSerr())
	}

	// Board-not-loaded gate: a session that never called /auction/status. (No goods grant
	// needed — the board gate rejects before any diff is built.)
	k2, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("prepare k2 failed: %v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k2)
	}
	k2.ReqAuctionRegister(cms.AuctionCategoryItem, goodsNo, 0, 100, 1)
	if k2.GetLastSerr() != serr.CodeInvalidState {
		t.Fatalf(color.Red("no board: want InvalidState, got %v"), k2.GetLastSerr())
	}
}

// TestAuctionBuyReceiveProceedsFlow: the full seller→buyer→settlement round trip, plus the
// stale-listing rejections (double buy, double collect).
func TestAuctionBuyReceiveProceedsFlow(t *testing.T) {
	auction.SetActivationDelayFn(func() time.Duration { return 0 })
	defer auction.RestoreActivationDelayFn()

	seller, goodsNo := auctionSeller(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(seller)
	}
	const price, count = int64(1000), int32(10)
	product := registerListing(t, seller, goodsNo, price, count)

	// The buyer receives goods, so it needs a placed storage too (capacity gate).
	buyer, _ := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(buyer)
	}
	buyer.CheatItem(cms.ItemNoGold, 1_000_000)

	buyer.ReqAuctionBuy(product.Id)
	if buyer.GetLastErr() != nil {
		t.Fatalf(color.Red("buy failed: %v"), buyer.GetLastErr())
	}
	buyResp := buyer.LastL2cPacket().(*l2c.FAuctionBuy)
	if buyResp.Product.State != cms.AuctionStateSold {
		t.Fatalf(color.Red("buy state: want sold, got %v"), buyResp.Product.State)
	}
	if got := itemDeltaOf(buyResp.ItemDiff, cms.ItemNoGold); got != -price {
		t.Fatalf(color.Red("buy gold delta: want %d, got %d"), -price, got)
	}
	// The product is NOT granted directly — it rides the delivery mail.
	if got := itemDeltaOf(buyResp.ItemDiff, goodsNo); got != 0 {
		t.Fatalf(color.Red("buy must not grant goods directly, got delta %d"), got)
	}
	if buyResp.Mail.CmsId != cms.MailNoAuctionBuy {
		t.Fatalf(color.Red("buy mail cms: want %v, got %v"), cms.MailNoAuctionBuy, buyResp.Mail.CmsId)
	}

	// Receiving the mail is where the goods (and their acquisition semantics) arrive.
	buyer.ReqMailStatus() // load the mailbox (receive requires it)
	buyer.ReqMailReceive(buyResp.Mail.MailId)
	if buyer.GetLastErr() != nil {
		t.Fatalf(color.Red("buy mail receive failed: %v"), buyer.GetLastErr())
	}
	mailResp := buyer.LastL2cPacket().(*l2c.FMailReceive)
	if got := itemDeltaOf(mailResp.ItemDiff, goodsNo); got != int64(count) {
		t.Fatalf(color.Red("mail delivery delta: want %d, got %d"), count, got)
	}

	// A second buy of the same listing loses to the state check.
	buyer.ReqAuctionBuy(product.Id)
	if buyer.GetLastSerr() != serr.CodeAuctionAlreadySold {
		t.Fatalf(color.Red("re-buy: want AlreadySold, got %v"), buyer.GetLastSerr())
	}

	// The seller's board reload shows SOLD.
	seller.ReqAuctionStatus()
	status := seller.LastL2cPacket().(*l2c.FAuctionStatus)
	var sold bool
	for _, p := range status.Products {
		if p.Id == product.Id && p.State == cms.AuctionStateSold {
			sold = true
		}
	}
	if !sold {
		t.Fatalf(color.Red("seller board missing SOLD listing %d"), product.Id)
	}

	// Settlement: price − commission, then the listing is DONE and cannot be re-collected.
	seller.ReqAuctionReceiveProceeds([]cms.FAuctionProductId{product.Id})
	if seller.GetLastErr() != nil {
		t.Fatalf(color.Red("receiveProceeds failed: %v"), seller.GetLastErr())
	}
	recvResp := seller.LastL2cPacket().(*l2c.FAuctionReceiveProceeds)
	wantProceeds := price - wauction.SaleCommission(price)
	if got := itemDeltaOf(recvResp.ItemDiff, cms.ItemNoGold); got != wantProceeds {
		t.Fatalf(color.Red("proceeds delta: want %d, got %d"), wantProceeds, got)
	}

	seller.ReqAuctionReceiveProceeds([]cms.FAuctionProductId{product.Id})
	if seller.GetLastSerr() != serr.CodeAuctionNotSold {
		t.Fatalf(color.Red("re-collect: want NotSold, got %v"), seller.GetLastSerr())
	}
}

// TestAuctionSelfPurchaseBlocked: the go server rejects buying one's own listing
// (CodeAuctionCannotBuyOwn). The localbackend intentionally diverges (allows it).
func TestAuctionSelfPurchaseBlocked(t *testing.T) {
	auction.SetActivationDelayFn(func() time.Duration { return 0 })
	defer auction.RestoreActivationDelayFn()

	seller, goodsNo := auctionSeller(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(seller)
	}
	product := registerListing(t, seller, goodsNo, 1000, 5)

	seller.ReqAuctionBuy(product.Id)
	if seller.GetLastSerr() != serr.CodeAuctionCannotBuyOwn {
		t.Fatalf(color.Red("self buy: want CannotBuyOwn, got %v"), seller.GetLastSerr())
	}
}

func TestAuctionCancelReturnsEscrow(t *testing.T) {
	seller, goodsNo := auctionSeller(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(seller)
	}
	const count = int32(10)
	product := registerListing(t, seller, goodsNo, 1000, count)

	seller.ReqAuctionCancel(product.Id)
	if seller.GetLastErr() != nil {
		t.Fatalf(color.Red("cancel failed: %v"), seller.GetLastErr())
	}
	resp := seller.LastL2cPacket().(*l2c.FAuctionCancel)
	if resp.Mail.CmsId != cms.MailNoAuctionCancel {
		t.Fatalf(color.Red("cancel mail cms: want %v, got %v"), cms.MailNoAuctionCancel, resp.Mail.CmsId)
	}

	// The escrow returns via the mail, not directly into the warehouse.
	seller.ReqMailStatus()
	seller.ReqMailReceive(resp.Mail.MailId)
	if seller.GetLastErr() != nil {
		t.Fatalf(color.Red("cancel mail receive failed: %v"), seller.GetLastErr())
	}
	mailResp := seller.LastL2cPacket().(*l2c.FMailReceive)
	if got := itemDeltaOf(mailResp.ItemDiff, goodsNo); got != int64(count) {
		t.Fatalf(color.Red("escrow return delta: want %d, got %d"), count, got)
	}

	// The row is deleted — a second cancel finds nothing, and the DB agrees.
	seller.ReqAuctionCancel(product.Id)
	if seller.GetLastSerr() != serr.CodeAuctionNotFound {
		t.Fatalf(color.Red("re-cancel: want NotFound, got %v"), seller.GetLastSerr())
	}
	if row, err := wdb.LoadAuction(product.Id); err != nil || row != nil {
		t.Fatalf(color.Red("cancelled row must be gone: row=%v err=%v"), row, err)
	}
}

func TestAuctionReregisterExpiredOnly(t *testing.T) {
	seller, goodsNo := auctionSeller(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(seller)
	}
	product := registerListing(t, seller, goodsNo, 1000, 5)

	// Not expired yet — rejected.
	seller.ReqAuctionReregister(product.Id, 2000)
	if seller.GetLastSerr() != serr.CodeAuctionNotExpired {
		t.Fatalf(color.Red("active reregister: want NotExpired, got %v"), seller.GetLastSerr())
	}

	// Force-expire in the DB, then reload the board (the route validates expiry from the
	// board snapshot, which /auction/status refreshes from the DB).
	wdb.GetDbe().Modify(
		"UPDATE auctions SET expiration_dt = DATE_SUB(NOW(), INTERVAL 1 HOUR) WHERE id = ?",
		product.Id)
	seller.ReqAuctionStatus()

	seller.ReqAuctionReregister(product.Id, 2000)
	if seller.GetLastErr() != nil {
		t.Fatalf(color.Red("reregister failed: %v"), seller.GetLastErr())
	}
	resp := seller.LastL2cPacket().(*l2c.FAuctionReregister)
	if resp.Product.Price != 2000 || resp.Product.State != cms.AuctionStateListed {
		t.Fatalf(color.Red("bad reregistered product: %+v"), resp.Product)
	}
	if int64(resp.Product.ExpirationTimeUnixSec) <= timeop.UnixSecNow().Unix() {
		t.Fatalf(color.Red("reregister must refresh expiry: %d"), resp.Product.ExpirationTimeUnixSec)
	}
	if fee := wauction.ListingFee(2000); fee > 0 {
		if got := itemDeltaOf(resp.ItemDiff, cms.ItemNoGold); got != -fee {
			t.Fatalf(color.Red("reregister fee delta: want %d, got %d"), -fee, got)
		}
	}
}

// TestAuctionQueryProductsSort: the three sort policies order my two listings correctly.
// Assertions filter to MY listing ids — the dev DB may hold other (leftover) listings.
func TestAuctionQueryProductsSort(t *testing.T) {
	auction.SetActivationDelayFn(func() time.Duration { return 0 })
	defer auction.RestoreActivationDelayFn()

	seller, goodsNo := auctionSeller(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(seller)
	}

	// A: unit price 100 (1000/10), registered FIRST. B: unit price 500, registered SECOND.
	a := registerListing(t, seller, goodsNo, 1000, 10)
	b := registerListing(t, seller, goodsNo, 500, 1)

	myOrder := func(policy cms.EAuctionSortPolicy) []cms.FAuctionProductId {
		seller.ReqAuctionQueryProducts(cms.AuctionCategoryItem, policy, 1)
		if seller.GetLastErr() != nil {
			t.Fatalf(color.Red("query failed: %v"), seller.GetLastErr())
		}
		resp := seller.LastL2cPacket().(*l2c.FAuctionQueryProducts)
		var ids []cms.FAuctionProductId
		for _, p := range resp.Products {
			if p.Id == a.Id || p.Id == b.Id {
				ids = append(ids, p.Id)
			}
		}
		return ids
	}

	if got := myOrder(cms.AuctionSortPolicyPriceLow); len(got) != 2 || got[0] != a.Id {
		t.Fatalf(color.Red("price_low: want [a b], got %v (a=%d b=%d)"), got, a.Id, b.Id)
	}
	if got := myOrder(cms.AuctionSortPolicyPriceHigh); len(got) != 2 || got[0] != b.Id {
		t.Fatalf(color.Red("price_high: want [b a], got %v (a=%d b=%d)"), got, a.Id, b.Id)
	}
	if got := myOrder(cms.AuctionSortPolicyRecent); len(got) != 2 || got[0] != b.Id {
		t.Fatalf(color.Red("recent: want [b a], got %v (a=%d b=%d)"), got, a.Id, b.Id)
	}
}

// auctionExpectCloseReject fires ONE close-handle (InvalidParam/InvalidState) reject from a
// DISPOSABLE bot and asserts the response code. handle:close EVICTS the session server-side,
// so such a reject must be a bot's TERMINAL call — never fired from a bot that keeps going.
// needBoard runs /auction/status first (toast-free) for routes behind the board gate.
func auctionExpectCloseReject(t *testing.T, needBoard bool, want serr.ECodeType, label string,
	fire func(k *kaiju.FKaiju)) {
	t.Helper()
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%s: prepare failed: %v"), label, err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	if needBoard {
		k.ReqAuctionStatus()
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("%s: status failed: %v"), label, k.GetLastErr())
		}
	}
	fire(k)
	if got := k.GetLastSerr(); got != want {
		t.Fatalf(color.Red("%s: want %v, got %v"), label, want, got)
	}
}

// TestAuctionRejectionMatrix sweeps every remaining player-reachable reject path across the
// five mutation routes + query (fast always-run regression; the same paths run cross-process
// in integration/k1_auction_test.go). Toast rejects fire inline on the living seller/buyer;
// close-handle (InvalidParam) rejects each fire from a disposable bot (session-evicting).
func TestAuctionRejectionMatrix(t *testing.T) {
	seller, goodsNo := auctionSeller(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(seller)
	}

	// --- register/query/receive close-handle shape rejections (disposable bots) ---
	auctionExpectCloseReject(t, true, serr.CodeInvalidParam, "count 0",
		func(k *kaiju.FKaiju) { k.ReqAuctionRegister(cms.AuctionCategoryItem, goodsNo, 0, 100, 0) })
	auctionExpectCloseReject(t, true, serr.CodeInvalidParam, "unknown no",
		func(k *kaiju.FKaiju) {
			k.ReqAuctionRegister(cms.AuctionCategoryItem, cms.FItemNo(99999999), 0, 100, 1)
		})
	auctionExpectCloseReject(t, true, serr.CodeInvalidParam, "unique count 2",
		func(k *kaiju.FKaiju) { k.ReqAuctionRegister(cms.AuctionCategoryUnique, 0, 0, 100, 2) })
	auctionExpectCloseReject(t, true, serr.CodeInvalidParam, "empty receive ids",
		func(k *kaiju.FKaiju) { k.ReqAuctionReceiveProceeds(nil) })
	auctionExpectCloseReject(t, false, serr.CodeInvalidParam, "query bad category",
		func(k *kaiju.FKaiju) {
			k.ReqAuctionQueryProducts(cms.EAuctionCategory(99), cms.AuctionSortPolicyRecent, 1)
		})
	auctionExpectCloseReject(t, false, serr.CodeInvalidParam, "query bad sort",
		func(k *kaiju.FKaiju) {
			k.ReqAuctionQueryProducts(cms.AuctionCategoryItem, cms.EAuctionSortPolicy(99), 1)
		})
	auctionExpectCloseReject(t, false, serr.CodeInvalidParam, "query page 0",
		func(k *kaiju.FKaiju) {
			k.ReqAuctionQueryProducts(cms.AuctionCategoryItem, cms.AuctionSortPolicyRecent, 0)
		})

	// --- max listings cap (expired-uncollected listings still occupy slots) ---
	capN := int(cms.AuctionMaxListingsPerUser)
	if capN > 0 && capN <= 20 {
		var extras []cms.FAuctionProductId
		for i := 0; i < capN; i++ {
			extras = append(extras, registerListing(t, seller, goodsNo, 100, 1).Id)
		}
		seller.ReqAuctionRegister(cms.AuctionCategoryItem, goodsNo, 0, 100, 1)
		if seller.GetLastSerr() != serr.CodeAuctionCannotRegisterMore {
			t.Fatalf(color.Red("over cap: want CannotRegisterMore, got %v"), seller.GetLastSerr())
		}
		for _, id := range extras {
			seller.ReqAuctionCancel(id)
			if seller.GetLastErr() != nil {
				t.Fatalf(color.Red("cap teardown cancel failed: %v"), seller.GetLastErr())
			}
		}
	}

	// --- buy rejections ---
	buyer, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("prepare buyer failed: %v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(buyer)
	}

	buyer.ReqAuctionBuy(cms.FAuctionProductId(1))
	if buyer.GetLastSerr() != serr.CodeAuctionNotFound {
		t.Fatalf(color.Red("bogus buy: want NotFound, got %v"), buyer.GetLastSerr())
	}

	// Still inside the activation cooldown (seam: a 1h delay).
	auction.SetActivationDelayFn(func() time.Duration { return time.Hour })
	delayed := registerListing(t, seller, goodsNo, 1000, 1)
	auction.RestoreActivationDelayFn()
	buyer.ReqAuctionBuy(delayed.Id)
	if buyer.GetLastSerr() != serr.CodeAuctionNotBuyableYet {
		t.Fatalf(color.Red("pre-activation buy: want NotBuyableYet, got %v"), buyer.GetLastSerr())
	}

	// Expired listing (activation in the past too, so the expiry gate is what fires).
	auction.SetActivationDelayFn(func() time.Duration { return 0 })
	defer auction.RestoreActivationDelayFn()
	expired := registerListing(t, seller, goodsNo, 1000, 1)
	wdb.GetDbe().Modify(
		"UPDATE auctions SET expiration_dt = DATE_SUB(NOW(), INTERVAL 1 HOUR) WHERE id = ?",
		expired.Id)
	buyer.ReqAuctionBuy(expired.Id)
	if buyer.GetLastSerr() != serr.CodeAuctionExpired {
		t.Fatalf(color.Red("expired buy: want Expired, got %v"), buyer.GetLastSerr())
	}

	// Insufficient gold: price above the fresh buyer's default wallet.
	dear := registerListing(t, seller, goodsNo, 10_000_000, 1)
	buyer.ReqAuctionBuy(dear.Id)
	if buyer.GetLastSerr() != serr.CodeInsufficientItem {
		t.Fatalf(color.Red("no gold: want InsufficientItem, got %v"), buyer.GetLastSerr())
	}

	// --- a real sale (for the settlement/reregister rejections below) ---
	cheap := registerListing(t, seller, goodsNo, 1000, 1)
	buyer.CheatItem(cms.ItemNoGold, 1_000_000)
	buyer.ReqAuctionBuy(cheap.Id)
	if buyer.GetLastErr() != nil {
		t.Fatalf(color.Red("sale setup buy failed: %v"), buyer.GetLastErr())
	}
	seller.ReqAuctionStatus() // reload: cheap=sold, dear/delayed/expired=listed

	// --- receiveProceeds rejections + dedupe (empty-ids is close-handle → disposable above) ---
	// A still-LISTED id has no archive row — the settlement validates against auction_sales,
	// so it is NotFound (NotSold = an archived-but-DONE row, the re-collect case).
	seller.ReqAuctionReceiveProceeds([]cms.FAuctionProductId{dear.Id})
	if seller.GetLastSerr() != serr.CodeAuctionNotFound {
		t.Fatalf(color.Red("listed collect: want NotFound, got %v"), seller.GetLastSerr())
	}
	buyer.ReqAuctionStatus()
	buyer.ReqAuctionReceiveProceeds([]cms.FAuctionProductId{cheap.Id}) // not the seller
	if buyer.GetLastSerr() != serr.CodeAuctionNotFound {
		t.Fatalf(color.Red("foreign collect: want NotFound, got %v"), buyer.GetLastSerr())
	}
	// Duplicated ids dedupe to ONE credit (asserted on the response ItemDiff — kaiju does
	// not fold auction diffs into its wallet).
	seller.ReqAuctionReceiveProceeds([]cms.FAuctionProductId{cheap.Id, cheap.Id})
	if seller.GetLastErr() != nil {
		t.Fatalf(color.Red("dedupe collect failed: %v"), seller.GetLastErr())
	}
	recvResp := seller.LastL2cPacket().(*l2c.FAuctionReceiveProceeds)
	want := 1000 - wauction.SaleCommission(1000)
	if got := itemDeltaOf(recvResp.ItemDiff, cms.ItemNoGold); got != want {
		t.Fatalf(color.Red("dedupe proceeds: want +%d, got +%d"), want, got)
	}
	if len(recvResp.Ids) != 1 {
		t.Fatalf(color.Red("dedupe ids: want 1, got %d"), len(recvResp.Ids))
	}

	// --- reregister rejections ---
	seller.ReqAuctionReregister(cms.FAuctionProductId(1), 2000)
	if seller.GetLastSerr() != serr.CodeAuctionNotFound {
		t.Fatalf(color.Red("bogus reregister: want NotFound, got %v"), seller.GetLastSerr())
	}
	seller.ReqAuctionReregister(cheap.Id, 2000) // sold (archived)
	if seller.GetLastSerr() != serr.CodeAuctionAlreadySold {
		t.Fatalf(color.Red("sold reregister: want AlreadySold, got %v"), seller.GetLastSerr())
	}
	seller.ReqAuctionStatus() // pick up the DB-poked expiry on `expired`
	seller.ReqAuctionReregister(expired.Id, 0)
	if seller.GetLastSerr() != serr.CodeAuctionNotRegisterablePrice {
		t.Fatalf(color.Red("reregister price 0: want NotRegisterablePrice, got %v"), seller.GetLastSerr())
	}
	// (query invalid-param cases fired from the disposable bots at the top — close-handle.)
}

// TestAuctionBuyGuardLostRace drives the wdb conditional-UPDATE guard directly: the second
// LISTED→SOLD claim of the same listing must fail its batch (0 rows matched) — this is the
// double-buy protection the route surfaces as CodeAuctionAlreadySold.
func TestAuctionBuyGuardLostRace(t *testing.T) {
	seller, goodsNo := auctionSeller(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(seller)
	}
	product := registerListing(t, seller, goodsNo, 1000, 5)

	p, err := wdb.LoadAuction(product.Id)
	if err != nil || p == nil {
		t.Fatalf(color.Red("load failed: %v %v"), p, err)
	}

	sold := *p
	sold.State = cms.AuctionStateSold
	sold.BuyerUserId = seller.UserId()
	sold.TransactionTime = timeop.UnixSecNow()

	if err := wdb.SaveAuctionBuy(seller.UserId(), genv.NewItemDiff(), nil, &sold); err != nil {
		t.Fatalf(color.Red("first claim must win: %v"), err)
	}
	if err := wdb.SaveAuctionBuy(seller.UserId(), genv.NewItemDiff(), nil, &sold); err == nil {
		t.Fatal(color.Red("second claim must lose the conditional guard"))
	}
}

// TestAuctionUniqueItemRoundTrip exercises the unique-item machinery end-to-end by
// temporarily extending the listable-itemtype gate (the v1 gate is goods-only, so the
// unique paths are unreachable without this test-time extension).
func TestAuctionUniqueItemRoundTrip(t *testing.T) {
	// Find any unique-type item in the CMS data.
	var uniqueRow *cms.FItemRow
	for _, row := range cms.Item {
		if cms.IsUniqueType(row.ItemType) {
			uniqueRow = row
			break
		}
	}
	if uniqueRow == nil {
		t.Skip("no unique-type item in cms data")
	}

	wauction.ListableItemTypes[uniqueRow.ItemType] = true
	defer delete(wauction.ListableItemTypes, uniqueRow.ItemType)
	auction.SetActivationDelayFn(func() time.Duration { return 0 })
	defer auction.RestoreActivationDelayFn()

	seller, _ := auctionSeller(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(seller)
	}

	seller.CheatNewUniqueItem(uniqueRow.No)
	if seller.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat unique failed: %v"), seller.GetLastErr())
	}
	granted := seller.LastL2cPacket().(*l2c.FCheatNewUniqueItem)
	var minted *co.FItem
	for i := range granted.ItemStatus {
		if granted.ItemStatus[i].No == uniqueRow.No {
			minted = &granted.ItemStatus[i]
		}
	}
	if minted == nil {
		t.Fatalf(color.Red("cheat response lacks the unique item %d"), uniqueRow.No)
	}

	seller.ReqAuctionRegister(cms.AuctionCategoryUnique, 0, minted.Id, 5000, 1)
	if seller.GetLastErr() != nil {
		t.Fatalf(color.Red("unique register failed: %v"), seller.GetLastErr())
	}
	product := seller.LastL2cPacket().(*l2c.FAuctionRegister).Product
	if product.Extra == "" {
		t.Fatal(color.Red("unique listing must carry extra (Lv/Opt) state"))
	}

	buyer, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("prepare buyer failed: %v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(buyer)
	}
	buyer.CheatItem(cms.ItemNoGold, 1_000_000)

	buyer.ReqAuctionBuy(product.Id)
	if buyer.GetLastErr() != nil {
		t.Fatalf(color.Red("unique buy failed: %v"), buyer.GetLastErr())
	}
	buyResp := buyer.LastL2cPacket().(*l2c.FAuctionBuy)
	if buyResp.Mail.CmsId != cms.MailNoAuctionBuy {
		t.Fatalf(color.Red("unique buy mail cms: want %v, got %v"), cms.MailNoAuctionBuy, buyResp.Mail.CmsId)
	}

	// The unique instance arrives via the delivery mail (lv/opt reconstructed by
	// wmail.ResolveAttachment from the attachment's lv/opt fields).
	buyer.ReqMailStatus()
	buyer.ReqMailReceive(buyResp.Mail.MailId)
	if buyer.GetLastErr() != nil {
		t.Fatalf(color.Red("unique mail receive failed: %v"), buyer.GetLastErr())
	}
	mailResp := buyer.LastL2cPacket().(*l2c.FMailReceive)
	var received *co.FItem
	for i := range mailResp.ItemDiff {
		if mailResp.ItemDiff[i].No == uniqueRow.No {
			received = &mailResp.ItemDiff[i]
		}
	}
	if received == nil {
		t.Fatalf(color.Red("buyer did not receive the unique item %d"), uniqueRow.No)
	}
	// The unique state must survive the escrow round trip (extra JSON → reconstruction).
	if received.Lv != minted.Lv {
		t.Fatalf(color.Red("unique Lv lost in escrow: want %d, got %d"), minted.Lv, received.Lv)
	}
	if minted.Opt != "" && received.Opt == "" {
		t.Fatalf(color.Red("unique Opt lost in escrow: want %q"), minted.Opt)
	}
}

// ---------------------------------------------------------------------------
// UI 확장분 테스트: queryProducts product_nos 필터 / querySalePrices 시세 /
// seller_name 비정규화 (auction UI가 요구한 3개 서버 확장).
// ---------------------------------------------------------------------------

// delSalePriceKeys drains EVERY 시세 day bucket on the dev Redis. Dev Redis persists
// between test runs (buckets carry a ~30-day TTL) and every dev bot shares one server, so
// absolute 시세 assertions must wipe the whole family first (the integration harness wipes
// the same `auction:*` prefix); also used as the deferred cleanup.
func delSalePriceKeys(t *testing.T) {
	t.Helper()
	ctx := context.Background()
	pattern := "auction:salePrices:*"
	var cursor uint64
	for {
		keys, next, err := wredis.Client().Scan(ctx, cursor, pattern, 100).Result()
		if err != nil {
			t.Fatalf(color.Red("scan sale price keys failed: %v"), err)
		}
		if len(keys) > 0 {
			if err := wredis.Client().Del(ctx, keys...).Err(); err != nil {
				t.Fatalf(color.Red("del sale price keys failed: %v"), err)
			}
		}
		cursor = next
		if cursor == 0 {
			return
		}
	}
}

// TestAuctionQueryProductsFilter: the product_nos name-search filter narrows the browse to
// the requested set, pages within the FILTERED set, and rejects an over-cap filter list.
// Assertions are membership/homogeneity-based — other suite tests may leave visible
// listings of the same goods on the shared dev board.
func TestAuctionQueryProductsFilter(t *testing.T) {
	auction.SetActivationDelayFn(func() time.Duration { return 0 })
	defer auction.RestoreActivationDelayFn()

	k, _ := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	nos := findGoodsItemNos(t, 2)
	k.CheatItem(nos[0], 10)
	k.CheatItem(nos[1], 10)
	k.CheatItem(cms.ItemNoGold, 1_000_000)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat failed: %v"), k.GetLastErr())
	}
	k.ReqAuctionStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("status failed: %v"), k.GetLastErr())
	}
	listingA := registerListing(t, k, nos[0], 1000, 10)
	listingB := registerListing(t, k, nos[1], 2000, 10)

	contains := func(products []co.FAuctionProduct, id cms.FAuctionProductId) bool {
		for _, p := range products {
			if p.Id == id {
				return true
			}
		}
		return false
	}

	// Filter to nos[0]: homogeneous rows, listing A visible, listing B absent.
	k.ReqAuctionQueryProductsFiltered(
		cms.AuctionCategoryItem, cms.AuctionSortPolicyRecent, 1, []cms.FItemNo{nos[0]})
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("filtered query failed: %v"), k.GetLastErr())
	}
	resp := k.LastL2cPacket().(*l2c.FAuctionQueryProducts)
	for _, p := range resp.Products {
		if p.ProductNo != nos[0] {
			t.Fatalf(color.Red("filter leak: product_no %v in a nos[0]-only query"), p.ProductNo)
		}
	}
	if !contains(resp.Products, listingA.Id) {
		t.Fatalf(color.Red("filtered query missing listing A %d"), listingA.Id)
	}
	if contains(resp.Products, listingB.Id) {
		t.Fatalf(color.Red("filtered query leaked listing B %d"), listingB.Id)
	}
	// last_page describes the FILTERED set: a partial first page must close the paging.
	if len(resp.Products) < int(cms.AuctionProductsPerPage) && resp.LastPage != 1 {
		t.Fatalf(color.Red("filtered last_page: want 1 on a partial page, got %d"), resp.LastPage)
	}

	// A two-entry filter returns both listings.
	k.ReqAuctionQueryProductsFiltered(
		cms.AuctionCategoryItem, cms.AuctionSortPolicyRecent, 1, nos)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("two-entry filtered query failed: %v"), k.GetLastErr())
	}
	resp = k.LastL2cPacket().(*l2c.FAuctionQueryProducts)
	if !contains(resp.Products, listingA.Id) || !contains(resp.Products, listingB.Id) {
		t.Fatalf(color.Red("%s"), "two-entry filter missing a listing")
	}

	// Over-cap filter list: only a crafted packet can produce it → InvalidParam
	// (handle:close evicts the session, so fire it from a disposable bot).
	auctionExpectCloseReject(t, false, serr.CodeInvalidParam, "filter over-cap",
		func(k *kaiju.FKaiju) {
			k.ReqAuctionQueryProductsFiltered(cms.AuctionCategoryItem,
				cms.AuctionSortPolicyRecent, 1,
				make([]cms.FItemNo, wauction.QueryProductNosMax+1))
		})
}

// TestAuctionQueryProductNosMaxInvariant: the cap must exceed the LISTABLE item row count —
// the client's name search resolves over listable (goods) rows, so while this holds a
// legitimate search can never overflow the cap (complete-results guarantee).
func TestAuctionQueryProductNosMaxInvariant(t *testing.T) {
	listable := 0
	for _, row := range cms.ItemArr {
		if wauction.ListableItemTypes[row.ItemType] {
			listable++
		}
	}
	if listable == 0 {
		t.Fatalf(color.Red("%s"), "no listable item rows — gate misconfigured?")
	}
	if wauction.QueryProductNosMax < listable {
		t.Fatalf(color.Red("QueryProductNosMax %d < listable rows %d — raise the cap"),
			wauction.QueryProductNosMax, listable)
	}
}

// TestAuctionSalePrices: the HTTP 시세 round trip — two sales at different unit prices land
// in today's bucket; querySalePrices aggregates them; a product with no history returns
// zeros. The server's salePrices keys are wiped first (absolute assertions).
func TestAuctionSalePrices(t *testing.T) {
	auction.SetActivationDelayFn(func() time.Duration { return 0 })
	defer auction.RestoreActivationDelayFn()

	seller, goodsNo := auctionSeller(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(seller)
	}
	nos := findGoodsItemNos(t, 2)

	delSalePriceKeys(t)
	defer delSalePriceKeys(t)

	// No history yet → all-zero stats.
	seller.ReqAuctionQuerySalePrices(cms.AuctionCategoryItem, nos[1])
	if seller.GetLastErr() != nil {
		t.Fatalf(color.Red("empty querySalePrices failed: %v"), seller.GetLastErr())
	}
	empty := seller.LastL2cPacket().(*l2c.FAuctionQuerySalePrices)
	if empty.Count != 0 || empty.Min != 0 || empty.Avg != 0 || empty.Max != 0 ||
		len(empty.DailyAvgs) != 0 {
		t.Fatalf(color.Red("empty stats not zero: %+v"), empty)
	}

	// Two sales today: unit prices 100 (1000/10) and 300 (3000/10).
	listing1 := registerListing(t, seller, goodsNo, 1000, 10)
	listing2 := registerListing(t, seller, goodsNo, 3000, 10)

	buyer, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("prepare buyer failed: %v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(buyer)
	}
	buyer.CheatItem(cms.ItemNoGold, 1_000_000)
	buyer.ReqAuctionBuy(listing1.Id)
	if buyer.GetLastErr() != nil {
		t.Fatalf(color.Red("buy 1 failed: %v"), buyer.GetLastErr())
	}
	buyer.ReqAuctionBuy(listing2.Id)
	if buyer.GetLastErr() != nil {
		t.Fatalf(color.Red("buy 2 failed: %v"), buyer.GetLastErr())
	}

	seller.ReqAuctionQuerySalePrices(cms.AuctionCategoryItem, goodsNo)
	if seller.GetLastErr() != nil {
		t.Fatalf(color.Red("querySalePrices failed: %v"), seller.GetLastErr())
	}
	stats := seller.LastL2cPacket().(*l2c.FAuctionQuerySalePrices)
	if stats.Count != 2 || stats.Min != 100 || stats.Max != 300 || stats.Avg != 200 {
		t.Fatalf(color.Red("stats: want count 2 min 100 avg 200 max 300, got %+v"), stats)
	}
	// Both sales are in TODAY's bucket — a single series entry holding today's average.
	if len(stats.DailyAvgs) != 1 || stats.DailyAvgs[0] != 200 {
		t.Fatalf(color.Red("daily series: want [200], got %v"), stats.DailyAvgs)
	}
}

// TestAuctionSalePricesGapFill: the wauction-level day-bucket window — sales seeded on
// synthetic PAST days (the time parameter is the test seam) produce a gap-filled series
// (a saleless day repeats the previous value; leading empty days are omitted).
func TestAuctionSalePricesGapFill(t *testing.T) {
	// A synthetic server id keeps this off every real bot's board.
	const synthServer = cms.FServerId(940870)
	goodsNo := findGoodsItemNos(t, 1)[0]
	ctx := context.Background()

	delSalePriceKeys(t)
	defer delSalePriceKeys(t)

	now := timeop.UnixSecNow()
	sale := func(price int64, count int32, at time.Time) {
		p := &genv.FAuctionProduct{
			ServerId:        synthServer,
			ProductCategory: cms.AuctionCategoryItem,
			ProductNo:       goodsNo,
			Price:           price,
			Count:           count,
		}
		if err := wauction.RecordSalePrice(ctx, p, at); err != nil {
			t.Fatalf(color.Red("record sale price failed: %v"), err)
		}
	}
	sale(1000, 10, now.AddDate(0, 0, -5)) // unit 100 five days ago
	sale(3000, 10, now.AddDate(0, 0, -2)) // unit 300 two days ago

	stats, err := wauction.QuerySalePrices(ctx, synthServer, cms.AuctionCategoryItem, goodsNo, now)
	if err != nil {
		t.Fatalf(color.Red("query sale prices failed: %v"), err)
	}
	// Days -5..0: [100, 100(gap), 100(gap), 300, 300(gap), 300(gap)] — leading 23 empty
	// days of the window are omitted.
	want := []int64{100, 100, 100, 300, 300, 300}
	if len(stats.DailyAvgs) != len(want) {
		t.Fatalf(color.Red("series length: want %d, got %v"), len(want), stats.DailyAvgs)
	}
	for i := range want {
		if stats.DailyAvgs[i] != want[i] {
			t.Fatalf(color.Red("series[%d]: want %d, got %v"), i, want[i], stats.DailyAvgs)
		}
	}
	if stats.Count != 2 || stats.Min != 100 || stats.Max != 300 || stats.Avg != 200 {
		t.Fatalf(color.Red("window stats: want count 2 min 100 avg 200 max 300, got %+v"), stats)
	}
}

// TestAuctionSellerName: the register-time nickname denormalization reaches every product
// surface — the register response, the seller board, and the Redis-served browse row.
func TestAuctionSellerName(t *testing.T) {
	auction.SetActivationDelayFn(func() time.Duration { return 0 })
	defer auction.RestoreActivationDelayFn()

	k, goodsNo := auctionSeller(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	product := registerListing(t, k, goodsNo, 1000, 10)
	if product.SellerName == "" {
		t.Fatalf(color.Red("%s"), "register response missing seller_name")
	}

	k.ReqAuctionStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("status failed: %v"), k.GetLastErr())
	}
	status := k.LastL2cPacket().(*l2c.FAuctionStatus)
	boardOk := false
	for _, p := range status.Products {
		if p.Id == product.Id && p.SellerName == product.SellerName {
			boardOk = true
		}
	}
	if !boardOk {
		t.Fatalf(color.Red("board row missing seller_name %q"), product.SellerName)
	}

	k.ReqAuctionQueryProductsFiltered(
		cms.AuctionCategoryItem, cms.AuctionSortPolicyRecent, 1, []cms.FItemNo{goodsNo})
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("browse failed: %v"), k.GetLastErr())
	}
	browse := k.LastL2cPacket().(*l2c.FAuctionQueryProducts)
	browseOk := false
	for _, p := range browse.Products {
		if p.Id == product.Id && p.SellerName == product.SellerName {
			browseOk = true
		}
	}
	if !browseOk {
		t.Fatalf(color.Red("browse row missing seller_name %q"), product.SellerName)
	}
}
