package main

import (
	"fs1/cms"
	"fs1/common/color"
	"fs1/lobbyd/wdb"
	"fs1/proto/l2c"
	"fs1/serr"
	"testing"

	"fs1/botm/kaiju"
)

// cargo_test.go — in-process integration tests for item/loadCargo · unloadCargo ·
// unloadAllCargo against a seeded docked FirstFleet + the dev DB. Mirrors the
// trade_test.go harness and reuses storage_test.go's buyStorage / placeFacility
// helpers (goods occupy storage capacity, so any test that holds goods in the
// itemstore first places a level-1 storage facility). Capacity-boundary amounts are
// DERIVED from the live CMS (storageCap = cms.StorageLevel[1].Capacity) — never
// hardcoded, so a StorageLevel data change cannot silently invalidate the fixtures.
// Trade prices likewise come from the live seam (trade_test.go's serverBuyTotal /
// serverBuyPrice) — the 시세 percent is stateful Redis data, so a BasePrice-derived
// expectation would drift.
//
// Session-teardown note: CodeInvalidParam is handle:close (logs the server session
// out), so those rejections are kept as the bot's LAST request; toast-handle
// rejections (port_too_far / fleet_cargo_full / insufficient_item) do not log out.

// findGoodsItemNos returns up to n distinct goods-category item numbers from CMS,
// or skips the test when fewer than n exist.
func findGoodsItemNos(t *testing.T, n int) []cms.FItemNo {
	t.Helper()
	var out []cms.FItemNo
	for _, row := range cms.ItemArr {
		if row.ItemType == cms.ItemTypeGoods {
			out = append(out, row.No)
			if len(out) == n {
				return out
			}
		}
	}
	t.Skipf("need %d goods items in CMS, found %d", n, len(out))
	return nil
}

// storageCap returns the level-1 storage capacity from the live CMS — the boundary the
// capacity tests derive every seed/expect amount from (see the header note).
func storageCap(t *testing.T) int {
	t.Helper()
	row, ok := cms.StorageLevel[1]
	if !ok || row.Capacity <= 0 {
		t.Skip("no level-1 StorageLevel row with a positive capacity in CMS")
	}
	return int(row.Capacity)
}

// dockedBotWithStorage logs a fresh bot in, buys + places a level-1 storage facility
// (capacity = cms.StorageLevel[1].Capacity) so the itemstore can hold goods, and returns
// the (reloaded) bot plus its FirstFleet idx. The bot is docked at the homestead
// (stationary). The caller must defer removeKaijuFromDb on the returned bot.
func dockedBotWithStorage(t *testing.T) (*kaiju.FKaiju, cms.FDefaultFleetNo) {
	t.Helper()
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	k, storageId := buyStorage(t, k)
	placeFacility(t, k, storageId, 5, 5)
	return k, firstFleetIdx(t, k)
}

// cargoAmount returns the FirstFleet's cargo amount for itemNo (0 if absent).
func cargoAmount(k *kaiju.FKaiju, idx cms.FDefaultFleetNo, itemNo cms.FItemNo) int64 {
	f := k.GetFleet()
	if f == nil || f.MapByIdx[idx] == nil {
		return 0
	}
	for _, slot := range f.MapByIdx[idx].Cargo {
		if slot.ItemNo == itemNo {
			return slot.Amount
		}
	}
	return 0
}

// cargoSlotFor returns the FirstFleet's cargo slot (amount, averageCost, found) for itemNo.
func cargoSlotFor(k *kaiju.FKaiju, idx cms.FDefaultFleetNo, itemNo cms.FItemNo) (int64, int32, bool) {
	f := k.GetFleet()
	if f == nil || f.MapByIdx[idx] == nil {
		return 0, 0, false
	}
	for _, slot := range f.MapByIdx[idx].Cargo {
		if slot.ItemNo == itemNo {
			return slot.Amount, slot.AverageCost, true
		}
	}
	return 0, 0, false
}

// dbAverageCost reads items.average_cost directly for the merge-path read-back assertion.
func dbAverageCost(t *testing.T, k *kaiju.FKaiju, itemNo cms.FItemNo) int32 {
	t.Helper()
	var cost int32
	err := wdb.GetDbe().QueryRow(
		"SELECT average_cost FROM items WHERE user_id = ? AND item_no = ?",
		k.UserId(), itemNo).Scan(&cost)
	if err != nil {
		t.Fatalf(color.Red("read-back average_cost failed: %v"), err)
	}
	return cost
}

// TestCargoLoadHappy: cheat goods into the itemstore, load some into the docked
// FirstFleet's cargo, and assert the itemstore was debited and the cargo slot got
// the count at AverageCost 0 (cheat-granted goods carry cost 0).
func TestCargoLoadHappy(t *testing.T) {
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	goodsNo := findGoodsItemNos(t, 1)[0]

	k.CheatItem(goodsNo, 30)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat goods failed: %v"), k.GetLastErr())
	}
	before := k.CountItem(goodsNo)

	const count int32 = 10
	k.ReqItemLoadCargo(idx, goodsNo, count)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("loadCargo failed: %v"), k.GetLastErr())
	}

	if got := before - k.CountItem(goodsNo); got != int(count) {
		t.Fatalf(color.Red("itemstore debit: want %d, got %d"), count, got)
	}
	amount, avg, ok := cargoSlotFor(k, idx, goodsNo)
	if !ok {
		t.Fatalf(color.Red("goods %d not in cargo after load"), goodsNo)
	}
	if amount != int64(count) {
		t.Fatalf(color.Red("cargo amount: want %d, got %d"), count, amount)
	}
	if avg != 0 {
		t.Fatalf(color.Red("cargo AverageCost: want 0 (cheat cost), got %d"), avg)
	}
}

// TestCargoUnloadHappy: load goods into cargo then unload them; the itemstore is
// credited back and the cargo slot is emptied (dropped).
func TestCargoUnloadHappy(t *testing.T) {
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	goodsNo := findGoodsItemNos(t, 1)[0]

	k.CheatItem(goodsNo, 20)
	k.ReqItemLoadCargo(idx, goodsNo, 20)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("loadCargo failed: %v"), k.GetLastErr())
	}
	afterLoad := k.CountItem(goodsNo)

	k.ReqItemUnloadCargo(idx, goodsNo, 20)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("unloadCargo failed: %v"), k.GetLastErr())
	}

	if got := k.CountItem(goodsNo) - afterLoad; got != 20 {
		t.Fatalf(color.Red("itemstore credit: want 20, got %d"), got)
	}
	if amt := cargoAmount(k, idx, goodsNo); amt != 0 {
		t.Fatalf(color.Red("cargo after unload: want 0, got %d"), amt)
	}
}

// TestCargoUnloadAllHappy: load two goods types into cargo, then "모두 하역" empties
// the whole hold in one transaction and credits both back to the itemstore.
func TestCargoUnloadAllHappy(t *testing.T) {
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	goods := findGoodsItemNos(t, 2)

	for _, no := range goods {
		k.CheatItem(no, 15)
		k.ReqItemLoadCargo(idx, no, 15)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("loadCargo %d failed: %v"), no, k.GetLastErr())
		}
	}
	base := map[cms.FItemNo]int{goods[0]: k.CountItem(goods[0]), goods[1]: k.CountItem(goods[1])}

	k.ReqItemUnloadAllCargo(idx)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("unloadAllCargo failed: %v"), k.GetLastErr())
	}

	for _, no := range goods {
		if got := k.CountItem(no) - base[no]; got != 15 {
			t.Fatalf(color.Red("unloadAll credit for %d: want 15, got %d"), no, got)
		}
		if amt := cargoAmount(k, idx, no); amt != 0 {
			t.Fatalf(color.Red("cargo for %d after unloadAll: want 0, got %d"), no, amt)
		}
	}
	f := k.GetFleet()
	if len(f.MapByIdx[idx].Cargo) != 0 {
		t.Fatalf(color.Red("cargo not fully emptied: %d slots remain"), len(f.MapByIdx[idx].Cargo))
	}
}

// TestCargoUnloadAllPartialFill: "전량 하역" fills the warehouse only up to its remaining
// capacity instead of rejecting the whole batch on overflow. With the itemstore pre-filled
// to (cap − 16) and 58 in cargo, exactly 16 (the headroom) moves, the itemstore lands on
// the cap, and 42 stays in the hold — the 84/100 example from the feature request,
// re-derived from the live capacity.
func TestCargoUnloadAllPartialFill(t *testing.T) {
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	goodsNo := findGoodsItemNos(t, 1)[0]
	cap := storageCap(t)
	if cap <= 58 {
		t.Skipf("level-1 capacity %d too small for the 58-cargo fixture", cap)
	}

	// Put 58 into cargo (cheat 58 -> itemstore 58, load all 58 -> itemstore 0, cargo 58),
	// then refill the itemstore to (cap − 16) so only 16 of the 58 fit under the cap.
	k.CheatItem(goodsNo, 58)
	k.ReqItemLoadCargo(idx, goodsNo, 58)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("loadCargo failed: %v"), k.GetLastErr())
	}
	k.CheatItem(goodsNo, cap-16)

	k.ReqItemUnloadAllCargo(idx)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("unloadAllCargo (partial) failed: %v"), k.GetLastErr())
	}

	if got := k.CountItem(goodsNo); got != cap {
		t.Fatalf(color.Red("partial unloadAll itemstore: want %d (cap), got %d"), cap, got)
	}
	if amt := cargoAmount(k, idx, goodsNo); amt != 42 {
		t.Fatalf(color.Red("partial unloadAll cargo leftover: want 42 (58-16), got %d"), amt)
	}
}

// TestCargoUnloadAllFullWarehouse: when the warehouse is already at capacity, "전량 하역"
// can admit nothing, so it rejects with CodeStorageCapacityExceeded and leaves the cargo
// untouched (no partial write).
func TestCargoUnloadAllFullWarehouse(t *testing.T) {
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	goodsNo := findGoodsItemNos(t, 1)[0]
	cap := storageCap(t)

	k.CheatItem(goodsNo, 20)
	k.ReqItemLoadCargo(idx, goodsNo, 20)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("loadCargo failed: %v"), k.GetLastErr())
	}
	k.CheatItem(goodsNo, cap) // itemstore == cap -> zero headroom
	cargoBefore := cargoAmount(k, idx, goodsNo)

	k.ReqItemUnloadAllCargo(idx)
	if k.GetLastSerr() != serr.CodeStorageCapacityExceeded {
		t.Fatalf(color.Red("full-warehouse unloadAll: want CodeStorageCapacityExceeded, got %v"), k.GetLastSerr())
	}
	if after := cargoAmount(k, idx, goodsNo); after != cargoBefore {
		t.Fatalf(color.Red("rejected unloadAll mutated cargo: before %d, after %d"), cargoBefore, after)
	}
}

// TestCargoLoadInsufficient: loading more than the itemstore holds is rejected with
// CodeInsufficientItem (toast) without mutating cargo.
func TestCargoLoadInsufficient(t *testing.T) {
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	goodsNo := findGoodsItemNos(t, 1)[0]
	k.CheatItem(goodsNo, 3)

	k.ReqItemLoadCargo(idx, goodsNo, 100)
	if k.GetLastSerr() != serr.CodeInsufficientItem {
		t.Fatalf(color.Red("over-load: want CodeInsufficientItem, got %v"), k.GetLastSerr())
	}
	if amt := cargoAmount(k, idx, goodsNo); amt != 0 {
		t.Fatalf(color.Red("rejected load mutated cargo: %d"), amt)
	}
}

// TestCargoLoadCargoFull: filling cargo to exactly the fleet's cargo capacity (100 —
// the default fleet's single ship_no 1 has CargoCapacity 100) succeeds and one more
// unit overflows → CodeFleetCargoFull (toast), cargo unchanged. Capacity-100 storage
// holds at most 100 goods at once, so the cap is reached in two cheat+load steps
// (100 then 1 more after the first load empties the itemstore).
func TestCargoLoadCargoFull(t *testing.T) {
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	goodsNo := findGoodsItemNos(t, 1)[0]

	k.CheatItem(goodsNo, 100) // == storage capacity boundary
	k.ReqItemLoadCargo(idx, goodsNo, 100)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("load to cap (100) should succeed: %v"), k.GetLastErr())
	}
	before := cargoAmount(k, idx, goodsNo)

	k.CheatItem(goodsNo, 1)             // itemstore now holds 1 (cargo holds 100)
	k.ReqItemLoadCargo(idx, goodsNo, 1) // 100+1 = 101 → overflow
	if k.GetLastSerr() != serr.CodeFleetCargoFull {
		t.Fatalf(color.Red("over cap: want CodeFleetCargoFull, got %v"), k.GetLastSerr())
	}
	if after := cargoAmount(k, idx, goodsNo); after != before {
		t.Fatalf(color.Red("rejected load mutated cargo: before %d, after %d"), before, after)
	}
}

// TestCargoUnloadMissing: unloading an item the fleet does not carry is rejected with
// CodeInsufficientItem (toast). No storage needed (rejected at the cargo gate).
func TestCargoUnloadMissing(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	idx := firstFleetIdx(t, k)
	goodsNo := findGoodsItemNos(t, 1)[0]

	k.ReqItemUnloadCargo(idx, goodsNo, 1)
	if k.GetLastSerr() != serr.CodeInsufficientItem {
		t.Fatalf(color.Red("unload missing: want CodeInsufficientItem, got %v"), k.GetLastSerr())
	}
}

// TestCargoLoadMovingFleet: a load issued while the FirstFleet is mid-voyage is
// rejected with CodePortTooFar (only docked fleets may load/unload). The moving gate
// precedes the sufficiency gate, so no goods/storage setup is needed.
func TestCargoLoadMovingFleet(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	_, _, dx, dy := findReachableTradablePort(t)
	if dx == 0 && dy == 0 {
		t.Skip("no navigable dock tile to start a voyage")
	}
	idx := firstFleetIdx(t, k)
	goodsNo := findGoodsItemNos(t, 1)[0]

	k.ReqFleetStatus()
	k.ReqFleetTarget(idx, dx, dy) // start voyage, do NOT arrive → moving
	if k.GetLastErr() != nil {
		t.Skipf("cannot target dock (%d,%d): %v", dx, dy, k.GetLastErr())
	}

	k.ReqItemLoadCargo(idx, goodsNo, 1)
	if k.GetLastSerr() != serr.CodePortTooFar {
		t.Fatalf(color.Red("moving-fleet load: want CodePortTooFar, got %v"), k.GetLastSerr())
	}
}

// TestCargoUnloadBlendReadBack is the load-bearing average_cost test: an itemstore
// stack of cost 0 blended with an unload of cost P must end at P/2, persisted as an
// ABSOLUTE value (read straight back from items.average_cost). Buying at a port is the
// only way to put a nonzero-cost slot in cargo (trade/buy sets cargo cost = price), so
// this test parks at a reachable market port. Amounts are 50/50 so the post-unload
// itemstore total (100) fits the level-1 storage capacity.
func TestCargoUnloadBlendReadBack(t *testing.T) {
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port, goods, dx, dy := findReachableTradablePort(t)
	if port == nil {
		t.Skip("no reachable tradable port within the trade gate")
	}
	// P = the seam's live PRE-TAX unit buy price (the cost basis trade/buy records on the
	// cargo slot); the request echoes the seam's tax-included TOTAL — the 시세 percent is
	// stateful, so BasePrice-derived expectations would drift (see the header note).
	p := serverBuyPrice(port, goods)
	if p <= 0 {
		t.Skip("goods has no positive live buy price — cannot produce a distinguishing blend")
	}
	parkFleetAtDock(t, k, idx, dx, dy)

	// Seed the itemstore with 50 of the goods at cost 0 (cheat grants cost 0).
	k.CheatItem(goods.ItemNo, 50)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat goods failed: %v"), k.GetLastErr())
	}
	// Buy 50 of the SAME goods at unit price P → cargo slot {goods.ItemNo, 50, P}.
	total := serverBuyTotal(port, goods, 50)
	k.CheatItem(cms.ItemNoGold, int(total)+1000)
	k.ReqTradeBuy(port.No, goods.No, total, 50)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("trade/buy failed: %v"), k.GetLastErr())
	}

	// Unload the 50 cost-P units into the itemstore (which holds 50 at cost 0).
	// Blend: (50*0 + 50*P) / 100 = P/2.
	k.ReqItemUnloadCargo(idx, goods.ItemNo, 50)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("unloadCargo failed: %v"), k.GetLastErr())
	}

	if got := k.CountItem(goods.ItemNo); got != 100 {
		t.Fatalf(color.Red("itemstore amount: want 100, got %d"), got)
	}
	wantCost := int32((int64(0)*50 + int64(p)*50) / 100)
	if got := dbAverageCost(t, k, goods.ItemNo); got != wantCost {
		t.Fatalf(color.Red("blended average_cost read-back: want %d, got %d"), wantCost, got)
	}
}

// TestCargoLoadBadCount: a non-positive count is rejected with CodeInvalidParam.
// (handle:close → logs out; keep as the bot's only/last request.)
func TestCargoLoadBadCount(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	idx := firstFleetIdx(t, k)
	goodsNo := findGoodsItemNos(t, 1)[0]

	k.ReqItemLoadCargo(idx, goodsNo, 0)
	if k.GetLastSerr() != serr.CodeInvalidParam {
		t.Fatalf(color.Red("count<=0: want CodeInvalidParam, got %v"), k.GetLastSerr())
	}
}

// TestCargoLoadNonGoods: loading a non-goods item (gold = vault type) is rejected with
// CodeInvalidParam. (handle:close → logs out; keep as the bot's last request.)
func TestCargoLoadNonGoods(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	idx := firstFleetIdx(t, k)

	k.ReqItemLoadCargo(idx, cms.ItemNoGold, 1)
	if k.GetLastSerr() != serr.CodeInvalidParam {
		t.Fatalf(color.Red("non-goods load: want CodeInvalidParam, got %v"), k.GetLastSerr())
	}
}

// TestCargoLoadPropagatesSourceCost verifies acceptance criterion #2: after a load, the
// destination cargo slot's AverageCost equals the SOURCE itemstore stack's average_cost
// (not 0), and the consumed itemstore stack's REMAINING average_cost is unchanged. We
// first give the itemstore a nonzero-cost stack the only way it can arise — buy at a port
// (cargo cost = P) then unload into an empty itemstore (itemstore cost becomes P) — then
// load part of it back out and inspect the new cargo slot + the itemstore remainder.
func TestCargoLoadPropagatesSourceCost(t *testing.T) {
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port, goods, dx, dy := findReachableTradablePort(t)
	if port == nil {
		t.Skip("no reachable tradable port within the trade gate")
	}
	// P = the seam's live PRE-TAX unit buy price (the cargo cost basis); the request echoes
	// the seam's tax-included TOTAL (see the header note on live-derived trade prices).
	p := serverBuyPrice(port, goods)
	if p <= 0 {
		t.Skip("goods has no positive live buy price")
	}
	parkFleetAtDock(t, k, idx, dx, dy)

	// Seed itemstore: buy 50 @ P into cargo, then unload all 50 -> itemstore 50 @ cost P.
	total := serverBuyTotal(port, goods, 50)
	k.CheatItem(cms.ItemNoGold, int(total)+1000)
	k.ReqTradeBuy(port.No, goods.No, total, 50)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("trade/buy failed: %v"), k.GetLastErr())
	}
	k.ReqItemUnloadCargo(idx, goods.ItemNo, 50)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("seed unload failed: %v"), k.GetLastErr())
	}
	if got := dbAverageCost(t, k, goods.ItemNo); got != p {
		t.Fatalf(color.Red("seed itemstore cost: want %d, got %d"), p, got)
	}

	// Load 30 of the cost-P itemstore goods back into the (now empty) cargo hold.
	k.ReqItemLoadCargo(idx, goods.ItemNo, 30)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("loadCargo failed: %v"), k.GetLastErr())
	}

	// Cargo slot took the source cost P (AC#2).
	amount, avg, ok := cargoSlotFor(k, idx, goods.ItemNo)
	if !ok || amount != 30 {
		t.Fatalf(color.Red("cargo after load: amount %d ok=%v, want 30"), amount, ok)
	}
	if avg != p {
		t.Fatalf(color.Red("cargo AverageCost: want source cost %d, got %d"), p, avg)
	}
	// Consumed itemstore stack's remaining cost is UNCHANGED (still P, now 20 units).
	if got := dbAverageCost(t, k, goods.ItemNo); got != p {
		t.Fatalf(color.Red("itemstore remaining cost after load: want %d (unchanged), got %d"), p, got)
	}
	if got := k.CountItem(goods.ItemNo); got != 20 {
		t.Fatalf(color.Red("itemstore remaining amount: want 20, got %d"), got)
	}
}

// TestCargoRoundTripCostStable is the T1 cost-drift bound: repeatedly loading and
// unloading the same units must not drift the persisted average_cost beyond the accepted
// ±1-per-truncation-step bound. Moving a portion out and back blends the cargo portion (at
// the same cost) back into the same-cost itemstore remainder, so the cost must stay pinned.
func TestCargoRoundTripCostStable(t *testing.T) {
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port, goods, dx, dy := findReachableTradablePort(t)
	if port == nil {
		t.Skip("no reachable tradable port within the trade gate")
	}
	// P = the seam's live PRE-TAX unit buy price (the cargo cost basis); the request echoes
	// the seam's tax-included TOTAL (see the header note on live-derived trade prices).
	p := serverBuyPrice(port, goods)
	if p <= 0 {
		t.Skip("goods has no positive live buy price")
	}
	parkFleetAtDock(t, k, idx, dx, dy)

	// Seed itemstore with 60 @ cost P (buy 60 -> unload 60).
	total := serverBuyTotal(port, goods, 60)
	k.CheatItem(cms.ItemNoGold, int(total)+1000)
	k.ReqTradeBuy(port.No, goods.No, total, 60)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("trade/buy failed: %v"), k.GetLastErr())
	}
	k.ReqItemUnloadCargo(idx, goods.ItemNo, 60)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("seed unload failed: %v"), k.GetLastErr())
	}

	// 5 round-trips of a 25-unit portion: load 25 -> unload 25. Cost must stay within ±1.
	for i := range 5 {
		k.ReqItemLoadCargo(idx, goods.ItemNo, 25)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("round %d load failed: %v"), i, k.GetLastErr())
		}
		k.ReqItemUnloadCargo(idx, goods.ItemNo, 25)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("round %d unload failed: %v"), i, k.GetLastErr())
		}
		got := dbAverageCost(t, k, goods.ItemNo)
		if diff := int(got) - int(p); diff < -1 || diff > 1 {
			t.Fatalf(color.Red("round %d: cost drifted to %d (want within ±1 of %d)"), i, got, p)
		}
	}
}

// TestCargoUnloadStorageCapacityExceeded verifies the unload path is gated by the storage
// capacity check (the auto ValidateDiff gate): unloading enough goods to push the warehouse
// past its level-1 capacity is rejected with CodeStorageCapacityExceeded and the cargo is
// left untouched.
func TestCargoUnloadStorageCapacityExceeded(t *testing.T) {
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	goodsNo := findGoodsItemNos(t, 1)[0]
	cap := storageCap(t)

	// itemstore == cap. Load 30 into cargo -> itemstore cap-30, cargo 30.
	k.CheatItem(goodsNo, cap)
	k.ReqItemLoadCargo(idx, goodsNo, 30)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("loadCargo failed: %v"), k.GetLastErr())
	}
	// Refill itemstore back to the cap, so unloading the 30 from cargo overflows.
	k.CheatItem(goodsNo, 30)
	cargoBefore := cargoAmount(k, idx, goodsNo)

	k.ReqItemUnloadCargo(idx, goodsNo, 30) // cap + 30 > cap
	if k.GetLastSerr() != serr.CodeStorageCapacityExceeded {
		t.Fatalf(color.Red("over-capacity unload: want CodeStorageCapacityExceeded, got %v"), k.GetLastSerr())
	}
	if after := cargoAmount(k, idx, goodsNo); after != cargoBefore {
		t.Fatalf(color.Red("rejected unload mutated cargo: before %d, after %d"), cargoBefore, after)
	}
}

// TestCargoUnloadTracksGetItemLoadDoesNot is the T2 trackdiff test: unload (an itemstore
// acquisition) accumulates GetItem quest progress and returns a TrackDiff, while load (a
// cargo credit, not an inventory acquisition) accumulates NOTHING. A fake GetItem main
// quest keyed on a goods itemNo is injected so the accumulation is observable; counts are
// asserted as DELTAS from a post-setup baseline so any incidental grants (storage materials)
// don't matter.
func TestCargoUnloadTracksGetItemLoadDoesNot(t *testing.T) {
	goods := findGoodsItemNos(t, 1)
	if len(goods) == 0 {
		return // findGoodsItemNos already skipped
	}
	goodsNo := goods[0]

	// Inject a fake GetItem quest keyed on the goods itemNo (real CMS has none). Must be
	// swapped BEFORE login so the quest is loaded by the status sweep.
	restore := swapMainQuestCms([]*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeGetItem,
			ConditionValue1: int32(goodsNo), QuestCount: 1000000},
	})
	defer restore()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	k, storageId := buyStorage(t, k)
	placeFacility(t, k, storageId, 5, 5)
	idx := firstFleetIdx(t, k)

	questCount := func() int32 {
		k.ReqTrackStatus()
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
		}
		return k.LastL2cPacket().(*l2c.FTrackStatus).MainQuest.Count
	}

	const n int32 = 10
	baseline := questCount()

	// Cheat N goods into the itemstore — a normal acquisition, so it DOES accumulate.
	k.CheatItem(goodsNo, int(n))
	if got := questCount() - baseline; got != n {
		t.Fatalf(color.Red("cheat grant should accumulate +%d, got +%d"), n, got)
	}
	afterCheat := questCount()

	// Load N into cargo — a cargo credit, NOT an inventory acquisition → NO accumulation.
	k.ReqItemLoadCargo(idx, goodsNo, n)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("loadCargo failed: %v"), k.GetLastErr())
	}
	if got := questCount(); got != afterCheat {
		t.Fatalf(color.Red("load must NOT accumulate GetItem: count %d -> %d"), afterCheat, got)
	}

	// Unload N back into the itemstore — an acquisition → accumulates + returns a TrackDiff.
	k.ReqItemUnloadCargo(idx, goodsNo, n)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("unloadCargo failed: %v"), k.GetLastErr())
	}
	resp := k.LastL2cPacket().(*l2c.FItemUnloadCargo)
	if resp.TrackDiff.MainQuest.No == 0 {
		t.Fatalf(color.Red("unload response must carry a TrackDiff (MainQuest.No != 0), got %+v"), resp.TrackDiff)
	}
	if got := questCount() - afterCheat; got != n {
		t.Fatalf(color.Red("unload must accumulate GetItem +%d, got +%d"), n, got)
	}
}
