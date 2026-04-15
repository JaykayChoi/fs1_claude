package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*

import (
	"database/sql"
	"errors"
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/num"
	"fs1/common/random"
	"fs1/common/timeop"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmon"
	"fs1/proto/co"
	"maps"
	"slices"
	"testing"
	"time"

	"golang.org/x/exp/constraints"
)

func TestItemCombine(t *testing.T) {
	// login first
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}

	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	DisableUserInitialItems()
	defer RestoreUserInitialItems()

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ItemCombine(int32(cms.ItemNoMachiAntenna0), 1)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("Item combine must be failed with improper recipe"))
	}

	k.ItemCombine(int32(cms.ItemNoMachiAntenna0), 0)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("Item combine must be failed with improper try count"))
	}

	k.ItemCombine(int32(cms.ItemNoMachiAntenna1), 1)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("Item combine must be failed without cost items"))
	}

	k.CheatItem(cms.ItemNoMachiAntenna0, int(cms.ItemCombineMachiCost))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	k.ItemCombine(int32(cms.ItemNoMachiAntenna1), 1)
	if k.GetLastErr() != nil {
		t.Fatal(color.Red("Item combine failed"))
	}

	countAfter := k.CountItem(cms.ItemNoMachiAntenna0)
	if countAfter != 0 {
		t.Fatalf(color.Red("Left item count mismatch: %d != 0"), countAfter)
	}

	k.CheatItem(cms.ItemNoMachiAntenna0, int(cms.ItemCombineMachiCost))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	k.ItemCombine(int32(cms.ItemNoMachiAntenna1), 2)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("Item combine must be failed with insufficient cost items"))
	}

	k.CheatItem(cms.ItemNoMachiAntenna0, int(cms.ItemCombineMachiCost))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	k.ItemCombine(int32(cms.ItemNoMachiAntenna1), 2)
	if k.GetLastErr() != nil {
		t.Fatal(color.Red("Item combine failed"))
	}
}

func TestDpTransform(t *testing.T) {
	t.Skip("DpTransform is not possible now")

	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	kaiju.CheatToUnlock(k, cms.MateUnlockRow)

	testMateRow := cms.MateArr[0]
	k.CheatItem(testMateRow.MateItemNo, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat item: %v"), k.GetLastErr())
	}

	k.ItemDpTransform(testMateRow.MateItemNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Item dp transform failed: %v"), k.GetLastErr())
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k2Inven := k2.GetInven()
	if k2Inven.DpTransformedItems[testMateRow.MateItemNo] != true {
		t.Fatalf(color.Red("Item dp transform not found in clone: %v"), k2.GetLastErr())
	}

	k2.ItemCancelDpTransform(testMateRow.MateItemNo)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Item cancel dp transform failed: %v"), k2.GetLastErr())
	}

	if k2Inven.DpTransformedItems[testMateRow.MateItemNo] == true {
		t.Fatalf(color.Red("Item cancel dp transform not removed: %v"), k2.GetLastErr())
	}

	k3, err := prepareDevCloneToPlay(k2)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k3Inven := k3.GetInven()
	if len(k3Inven.DpTransformedItems) != 0 {
		t.Fatalf(color.Red("Item dp transform not removed in clone: %v"), k3.GetLastErr())
	}
}

func TestItemUnbox(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	fromItemRow := kaiju.FindItemToUnbox()
	if fromItemRow == nil {
		t.Fatal(color.Red("no item to unbox"))
	}

	countFromBefore := k.CountItem(fromItemRow.No)

	k.CheatItem(fromItemRow.No, 10)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat item: %v"), k.GetLastErr())
	}

	toItemNo := fromItemRow.ItemBoxNoRow.ExchangeItemNo[0]
	countToBefore := k.CountItem(toItemNo)

	k.ItemUnbox(fromItemRow.No, 10, toItemNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Item unbox failed: %v"), k.GetLastErr())
	}

	countFromAfter := k.CountItem(fromItemRow.No)
	if countFromBefore != countFromAfter {
		t.Fatalf(color.Red("from count should not change: %d != %d"), countFromAfter, countFromBefore)
	}

	countToAfter := k.CountItem(toItemNo)
	if countToAfter-countToBefore != int(fromItemRow.ItemBoxNoRow.ExchangeRatio)*10 {
		t.Fatalf(color.Red("to count unexpected: %d != %d"), countToAfter-countToBefore,
			int(fromItemRow.ItemBoxNoRow.ExchangeRatio)*10)
	}
}

func TestMaseki(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	kaiju.CheatToUnlock(k, cms.MasekiBindUnlockRow)

	masekiItemRow := kaiju.PickFirstMasekiItem()
	slot := masekiItemRow.MasekiNoRow.Slot - 1

	k.CheatNewUniqueItem(masekiItemRow.No)
	item := kaiju.PickFirstOwnedMasekiItem(k)
	if item == nil {
		t.Fatalf(color.Red("no maseki item: %v"), k.GetLastErr())
	}
	k.ItemChangeLock(item.GetId(), cms.ItemLockDecompose, true)
	k.ItemChangeLock(item.GetId(), cms.ItemLockEnchant, true)
	opt := item.ToUniqueItem().OptObj.(*co.FUniqueItemOptMs)
	if !opt.DecomposeLocked || !opt.EnchantLocked {
		t.Fatalf(color.Red("maseki item lock failed: %v"), k.GetLastErr())
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	item = kaiju.PickFirstOwnedMasekiItem(k2)
	if item == nil {
		t.Fatalf(color.Red("no maseki item: %v"), k2.GetLastErr())
	}
	opt = item.ToUniqueItem().OptObj.(*co.FUniqueItemOptMs)
	if !opt.DecomposeLocked || !opt.EnchantLocked {
		t.Fatalf(color.Red("maseki item lock failed: %v"), k2.GetLastErr())
	}

	k2.ItemChangeLock(item.GetId(), cms.ItemLockDecompose, false)
	k2.ItemChangeLock(item.GetId(), cms.ItemLockEnchant, false)
	opt = item.ToUniqueItem().OptObj.(*co.FUniqueItemOptMs)
	if opt.DecomposeLocked || opt.EnchantLocked {
		t.Fatalf(color.Red("maseki item unlock failed: %v"), k2.GetLastErr())
	}

	if len(opt.Enchant) != 0 {
		t.Fatalf(color.Red("maseki item enchant should be empty: %v"), k2.GetLastErr())
	}

	optionRow := cms.GetMasekiOptionByItemGrade(masekiItemRow.ItemGrade)
	k2.CheatItem(optionRow.EnchantItemNo, int(optionRow.EnchantItemAmount)*2)
	k2.ItemEnchantOpt(item.GetId())
	opt = item.ToUniqueItem().OptObj.(*co.FUniqueItemOptMs)
	if len(opt.Enchant) != int(optionRow.OptionCount3) {
		t.Fatalf(color.Red("maseki item enchant failed: %v"), k2.GetLastErr())
	}

	k2.ItemEnchantOpt(item.GetId())
	opt2 := item.ToUniqueItem().OptObj.(*co.FUniqueItemOptMs)
	if len(opt2.Enchant) != int(optionRow.OptionCount3) {
		t.Fatalf(color.Red("maseki item enchant failed: %v"), k2.GetLastErr())
	}

	k2.PresetBindMaseki(0, slot, item.GetId())
	k2.PresetBindMaseki(5, slot, item.GetId())
	k2.PresetDecomposeMaseki(item.GetId())
	if k2.GetUser().MasekiPresets.Presets[0].Slots[slot] != cms.ItemIdInvalid {
		t.Fatalf(color.Red("maseki item decompose failed: %v"), k2.GetLastErr())
	}
	if k2.GetUser().MasekiPresets.Presets[5].Slots[slot] != cms.ItemIdInvalid {
		t.Fatalf(color.Red("maseki item decompose failed: %v"), k2.GetLastErr())
	}

	k2.CheatNewUniqueItem(masekiItemRow.No)
	k2.CheatNewUniqueItem(masekiItemRow.No)
	ug := witem.GetUniqueGroup(k2.GetInven(), masekiItemRow.No)
	if ug.GetAmount() != 2 {
		t.Fatalf(color.Red("maseki item amount should be 2: %v"), k2.GetLastErr())
	}
	itemIds := []cms.FItemId{}
	for _, item := range ug.Items {
		itemIds = append(itemIds, item.GetId())
	}
	k2.PresetDecomposeMasekis(itemIds)
	if k2.CountItem(masekiItemRow.No) != 0 {
		t.Fatalf(color.Red("maseki item decompose all failed: %v"), k2.GetLastErr())
	}
}

func TestDropItemByMonTable(t *testing.T) {
	// login first
	rng := random.NewUnlocked()

	items := make([]co.FItem, 0)

	for _, mon := range cms.MonArr {
		if mon.DropItemPackNoRow == nil {
			continue
		}
		rows := mon.DropItemPackNoRow.DropItemNoRows
		weights := mon.DropItemPackNoRow.DropWeights
		drop := witem.DropItem(mon.DropItemPackNoRow.Ratio, rows, weights, rng)
		if !drop.No.IsInvalid() {
			items = append(items, drop)
		}
		drop = witem.DropItem(mon.DropItemPackNoRow.RatioFirst, rows, weights, rng)
		if !drop.No.IsInvalid() {
			items = append(items, drop)
		}
		drop = witem.DropItem(mon.DropItemPackNoRow.RatioBoss, rows, weights, rng)
		if !drop.No.IsInvalid() {
			items = append(items, drop)
		}
		drop = witem.DropItem(mon.DropItemPackNoRow.RatioHunt, rows, weights, rng)
		if !drop.No.IsInvalid() {
			items = append(items, drop)
		}
	}
	if len(items) == 0 {
		t.Fatalf("No items exist for monster drop reward")
	}
}

func TestItemDropByStageTable(t *testing.T) {
	// login first
	k, err := prepareGuestToPlay("")
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	for _, curStage := range cms.AdvStageArr {
		testMonDropByAdv(t, k, curStage)
	}

	items := make([]co.FItem, 0)
	vaults := make([]co.FItem, 0)
	for _, elem := range k.GetInven().MapByItemId {
		if elem.IsVaultType() {
			items = append(items, witem.ToProtoItem(elem))
		} else {
			vaults = append(vaults, witem.ToProtoItem(elem))
		}
	}
	if len(items) == 0 {
		t.Fatalf("No items exist for monster drop reward")
	}
	if len(vaults) == 0 {
		t.Fatalf("No vaults exist for monster drop reward")
	}
}

// go test . -v -run ^TestMasekiDrop -long
func TestMasekiDrop(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	myAlchemy := genv.NewMasekiAlchemy()
	rng := random.NewUnlocked()

	const tryCount = 1000

	for range tryCount {
		for _, packRow := range cms.MasekiDropPackArr {
			for grade := 1; grade <= int(cms.MaxMasekiAlchemyGrade); grade++ {
				myAlchemy.Grade = grade
				item, _ := witem.DropMaseki(packRow, myAlchemy, rng)
				t.Logf("drop pack: %d my alchemy grade: %d drop item no: %d drop amount: %d",
					packRow.No, grade, item.No, item.Amount)
				foundDropGrade := int32(0)
				for _, row := range packRow.MasekiDropNoRows {
					if row.ItemNo == item.No {
						foundDropGrade = row.DropGrade
						break
					}
				}
				if foundDropGrade == 0 {
					t.Fatalf(color.Red("no item in MasekiDrop: %d"), item.No)
				}
				foundRatio := int32(0)
				for _, row := range packRow.MasekiRatioPackNoRow.MasekiRatioNoRows {
					if row.AlchemyGrade == int32(grade) && row.DropGrade == foundDropGrade {
						foundRatio = row.Ratio
						break
					}
				}
				if foundRatio == 0 {
					t.Fatal(color.Red("not positive ratio"))
				}
				t.Logf("drop grade: %d ratio: %d", foundDropGrade, foundRatio)
			}
		}
	}
}

func TestShop(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	gconf.CheatBypassConsumeAd.Store(true)
	gconf.CheatBypassConsumeCash.Store(true)
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
		gconf.CheatBypassConsumeAd.Store(false)
		gconf.CheatBypassConsumeCash.Store(false)
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	myShop := k.GetShop()
	if myShop == nil {
		t.Fatal(color.Red("no shop"))
	}

	if len(myShop.Entries) != len(cms.ShopArr) {
		t.Fatalf(color.Red("invalid shop count: %d != %d"),
			len(myShop.Entries), len(cms.ShopArr))
	}

	for i, entry := range myShop.Entries {
		if entry.BuyCount != 0 {
			t.Fatalf(color.Red("invalid buy count: %d"), entry.BuyCount)
		}
		row := entry.Row
		if row.ShopIndex != int32(i) {
			t.Fatalf(color.Red("invalid shop index: %d"), entry.Row.ShopIndex)
		}
	}

	testEntry := kaiju.PickShopEntryToBuyToInven(k)
	if testEntry == nil {
		t.Fatal(color.Red("no test entry to buy"))
	}
	testRow := testEntry.Row
	if testRow.PayType == cms.PayTypeItem {
		k.CheatItem(testRow.PayItemNo, int(testRow.PayItemAmount))
	}
	if testRow.UnlockNoRow != nil {
		kaiju.CheatToUnlock(k, testRow.UnlockNoRow)
	}
	k.ShopBuy(testEntry, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("shop buy failed: %v"), k.GetLastErr())
	}
	if testEntry.BuyCount != 1 {
		t.Fatalf(color.Red("buy count mismatch: %d"), testEntry.BuyCount)
	}
	for _, gRow := range testRow.ShopGoodsPackNoRow.ShopGoodsNoRows {
		if gRow.ItemNoRow.ItemType == cms.ItemTypeRandomItem {
			continue
		}
		if k.CountItem(gRow.ItemNo) < int(gRow.ItemAmount) {
			t.Fatalf(color.Red("item not bought: %d"), gRow.ItemNo)
		}
	}

	test2Entry := kaiju.PickShopEntryToBuyToInven(k)
	if test2Entry == nil {
		return
	}
	test2Row := test2Entry.Row
	if test2Row.PayType == cms.PayTypeItem {
		k.CheatItem(test2Row.PayItemNo, int(test2Row.PayItemAmount))
	}
	if test2Row.UnlockNoRow != nil {
		kaiju.CheatToUnlock(k, test2Row.UnlockNoRow)
	}
	k.ContinueOnNoError(func() { k.ShopBuy(test2Entry, 1) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("shop buy failed: %v"), k.GetLastErr())
	}
	expectedBuyCount := 1
	if test2Entry == testEntry {
		expectedBuyCount++
	}

	t.Run("test-unique-item", func(t *testing.T) {
		testUniqueItemValid(t, k)
	})

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k2Entry := k2.GetShop().Entries[test2Row.ShopIndex]

	if k2Entry.BuyCount != expectedBuyCount {
		t.Fatalf(color.Red("buy count mismatch: %d"), k2Entry.BuyCount)
	}
	for _, gRow := range test2Row.ShopGoodsPackNoRow.ShopGoodsNoRows {
		if gRow.ItemNoRow.ItemType == cms.ItemTypeRandomItem {
			continue
		}

		if k2.CountItem(gRow.ItemNo) < int(gRow.ItemAmount)*expectedBuyCount {
			t.Fatalf(color.Red("item not bought: %d"), gRow.ItemNo)
		}
	}

	t.Run("test-unique-item-relogin", func(t *testing.T) {
		testUniqueItemValid(t, k2)
	})
}

func TestDiamondShop(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	testEntry := kaiju.PickCashShopEntryToBuyToInven(k)
	if testEntry == nil {
		t.Fatal(color.Red("no test entry to buy"))
	}
	testRow := testEntry.Row
	t.Logf("test diamond shop entry: %s", testRow.GoodsTextNoRow.Text)
	k.CheatItem(cms.ItemNoDiamond, int(testRow.DiamondAmount))
	beforeDiaAmount := k.CountItem(cms.ItemNoDiamond)

	if testRow.UnlockNoRow != nil {
		kaiju.CheatToUnlock(k, testRow.UnlockNoRow)
	}
	k.ShopBuyDiamondItem(testEntry, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("shop buy failed: %v"), k.GetLastErr())
	}
	if testEntry.BuyCount != 1 {
		t.Fatalf(color.Red("buy count mismatch: %d"), testEntry.BuyCount)
	}
	for _, gRow := range testRow.ShopGoodsPackNoRow.ShopGoodsNoRows {
		if gRow.ItemNoRow.ItemType == cms.ItemTypeRandomItem {
			continue
		}
		if k.CountItem(gRow.ItemNo) < int(gRow.ItemAmount) {
			t.Fatalf(color.Red("item not bought: %d"), gRow.ItemNo)
		}
	}

	afterDiaAmount := k.CountItem(cms.ItemNoDiamond)
	if afterDiaAmount != beforeDiaAmount-int(testRow.DiamondAmount) {
		t.Fatalf(color.Red("diamond amount mismatch: %d != %d - %d"),
			afterDiaAmount, beforeDiaAmount-int(testRow.DiamondAmount), testRow.DiamondAmount)
	}

	test2Entry := kaiju.PickCashShopEntryToBuyToInven(k)
	if test2Entry == nil {
		t.Logf("no second test entry to buy")
		return
	}

	test2Row := test2Entry.Row
	k.CheatItem(cms.ItemNoDiamond, int(test2Row.DiamondAmount))

	if test2Row.UnlockNoRow != nil {
		kaiju.CheatToUnlock(k, test2Row.UnlockNoRow)
	}
	k.ContinueOnNoError(func() { k.ShopBuyDiamondItem(test2Entry, 1) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("shop buy failed: %v"), k.GetLastErr())
	}
	expectedBuyCount := 1
	if test2Entry == testEntry {
		expectedBuyCount++
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k2Entry := k2.GetShop().Entries[test2Row.ShopIndex]

	if k2Entry.BuyCount != expectedBuyCount {
		t.Fatalf(color.Red("buy count mismatch: %d"), k2Entry.BuyCount)
	}
	for _, gRow := range test2Row.ShopGoodsPackNoRow.ShopGoodsNoRows {
		if gRow.ItemNoRow.ItemType == cms.ItemTypeRandomItem {
			continue
		}

		if k2.CountItem(gRow.ItemNo) < int(gRow.ItemAmount)*expectedBuyCount {
			t.Fatalf(color.Red("item not bought: %d"), gRow.ItemNo)
		}
	}
}

func TestForbiddenShop(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	testEntry := kaiju.PickCashShopEntryToBuyToInven(k)
	if testEntry == nil {
		t.Fatal(color.Red("no test entry to buy"))
	}
	testRow := testEntry.Row
	t.Logf("test diamond shop entry: %s", testRow.GoodsTextNoRow.Text)
	k.CheatItem(cms.ItemNoDiamond, int(testRow.DiamondAmount))

	cvar := gconf.Var()
	oldArr := cvar.ForbiddenShopNoArr
	cvar.ForbiddenShopNoArr = []cms.FShopNo{testRow.No}
	gconf.SetVar(cvar)

	defer func() {
		cvar.ForbiddenShopNoArr = oldArr
		gconf.SetVar(cvar)
	}()

	if testRow.UnlockNoRow != nil {
		kaiju.CheatToUnlock(k, testRow.UnlockNoRow)
	}
	k.ShopBuyDiamondItem(testEntry, 1)
	if k.GetLastErr() == nil {
		t.Fatalf(color.Red("shop buy must be failed: %v"), k.GetLastErr())
	}

	t.Logf("Error: %v", k.GetLastErr())
}

func TestDominoDealInPeriod(t *testing.T) {
	testDeal := kaiju.FindDominoDealPackInPeriod()
	if testDeal == nil {
		t.Skip("no domino deal in period")
	}

	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	gconf.CheatBypassConsumeAd.Store(true)
	gconf.CheatBypassConsumeCash.Store(true)
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
		gconf.CheatBypassConsumeAd.Store(false)
		gconf.CheatBypassConsumeCash.Store(false)
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	kaiju.CheatToUnlock(k, testDeal.UnlockNoRow)

	testRow := testDeal.DominoDealNoRows[0].ShopNoRow
	testEntry := kaiju.FindShopEntryByShopNo(k, testRow.No)
	if testEntry == nil {
		t.Fatal(color.Red("no test entry to buy"))
	}

	now := time.Now()
	if testEntry.Row.GoodsReleaseDate.After(now) {
		oldTime := testEntry.Row.GoodsReleaseDate
		t.Logf("adjusting release date from %v to past", oldTime)
		testEntry.Row.GoodsReleaseDate = now.Add(time.Hour * -1)
		defer func() {
			testEntry.Row.GoodsReleaseDate = oldTime
		}()
	}
	if testEntry.Row.GoodsExpireDate.Before(now) {
		oldTime := testEntry.Row.GoodsExpireDate
		t.Logf("adjusting expire date from %v to future", oldTime)
		testEntry.Row.GoodsExpireDate = now.Add(time.Hour * 1)
		defer func() {
			testEntry.Row.GoodsExpireDate = oldTime
		}()
	}

	if testRow.PayType == cms.PayTypeItem {
		k.CheatItem(testRow.PayItemNo, int(testRow.PayItemAmount))
	}
	if testRow.UnlockNoRow != nil {
		kaiju.CheatToUnlock(k, testRow.UnlockNoRow)
	}
	k.ShopBuy(testEntry, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("shop buy failed: %v"), k.GetLastErr())
	}
	if testEntry.BuyCount != 1 {
		t.Fatalf(color.Red("buy count mismatch: %d"), testEntry.BuyCount)
	}
}

func TestDominoDealInTrack(t *testing.T) {
	testDeal := kaiju.FindDominoDealPackInTrack(cms.TrackingTypeHeroLv)
	if testDeal == nil {
		t.Skip("no domino deal in track")
	}

	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	gconf.CheatBypassConsumeAd.Store(true)
	gconf.CheatBypassConsumeCash.Store(true)
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
		gconf.CheatBypassConsumeAd.Store(false)
		gconf.CheatBypassConsumeCash.Store(false)
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	kaiju.CheatToUnlock(k, testDeal.UnlockNoRow)

	lvRow, err := cms.GetHeroLv(int(testDeal.Count))
	if err != nil {
		t.Skip("no hero lv row for domino deal")
	}

	k.ContinueOnNoError(func() { k.CheatItem(cms.ItemNoExp, int(lvRow.ExpAcc)) })

	k.ShopDominoDealOpen(testDeal.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("domino deal open failed: %v"), k.GetLastErr())
	}

	if _, exist := k.Store().Shop.DominoDeals[testDeal.No]; !exist {
		t.Fatalf(color.Red("domino deal not found after open: %d"), testDeal.No)
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if _, exist := k2.Store().Shop.DominoDeals[testDeal.No]; !exist {
		t.Fatalf(color.Red("domino deal not found in clone after open: %d"), testDeal.No)
	}

	if len(testDeal.DominoDealNoRows) == 0 {
		t.Skip("no domino deal in pack")
	}

	testRow := testDeal.DominoDealNoRows[0].ShopNoRow
	testEntry := kaiju.FindShopEntryByShopNo(k2, testRow.No)
	if testEntry == nil {
		t.Fatal(color.Red("no test entry to buy"))
	}

	if testRow.UnlockNoRow != nil {
		kaiju.CheatToUnlock(k, testRow.UnlockNoRow)
	}

	k2.ShopBuy(testEntry, 1)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("shop buy failed: %v"), k.GetLastErr())
	}
	if testEntry.BuyCount != 1 {
		t.Fatalf(color.Red("buy count mismatch: %d"), testEntry.BuyCount)
	}
}

func TestPublicCoupon(t *testing.T) {
	testPack := kaiju.PickPublicCouponToRedeem()
	if testPack == nil {
		t.Skip("no public coupon to redeem")
	}

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.TrackCouponRedeem(testPack.RedeemCode)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("coupon redeem failed: %v"), k.GetLastErr())
	}

	for _, row := range testPack.PublicCouponNoRows {
		if k.CountItem(row.ItemNo) < int(row.Amount) {
			t.Fatalf(color.Red("coupon item not redeemed: %d"), row.ItemNo)
		}
	}

	k.TrackCouponRedeem(testPack.RedeemCode)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("coupon redeem should fail with already redeemed code"))
	}

	t.Logf("Error: %v", k.GetLastErr())
}

func TestVipCoupon(t *testing.T) {
	testRow := kaiju.PickVipCouponToRedeem()
	if testRow == nil {
		t.Skip("no vip coupon to redeem")
	}

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.TrackCouponRedeem(testRow.RedeemCode)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("coupon redeem failed: %v"), k.GetLastErr())
	}

	k2, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k2)
	}

	k2.TrackCouponRedeem(testRow.RedeemCode)
	if k2.GetLastErr() == nil {
		t.Fatal(color.Red("coupon redeem should fail with already redeemed code"))
	}

	testPackRow := testRow.VipCouponPackNoRow
	if len(testPackRow.VipCouponCodeNoRows) < 2 {
		t.Skip("not enough(2) vip coupon codes to test")
	}

	test2Row := testPackRow.VipCouponCodeNoRows[1]
	k.TrackCouponRedeem(test2Row.RedeemCode)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("coupon redeem should fail with same pack, same account"))
	}

	k2.TrackCouponRedeem(test2Row.RedeemCode)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("coupon redeem failed: %v"), k2.GetLastErr())
	}
}

func TestCheckIn(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	startTime := time.Now()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	myCheckIn := k.GetCheckIn()
	if myCheckIn == nil {
		t.Fatal(color.Red("no checkin"))
	}

	status := k.GetLastCheckInStatus()
	if status == nil {
		t.Fatal(color.Red("no checkin status"))
	}
	if len(status.Offline.ItemDiff) != 0 {
		t.Fatal(color.Red("invalid offline reward"))
	}
	if len(myCheckIn.AdTickets) == 0 || myCheckIn.AdTickets[0].IsLoaded == false {
		t.Fatal(color.Red("no ad ticket"))
	}
	if myCheckIn.AdTickets[0].Amount != int(myCheckIn.AdTickets[0].Row.MaxTicketAmount) {
		t.Fatalf(color.Red("invalid ad ticket amount: %d"), myCheckIn.AdTickets[0].Amount)
	}

	for _, itemTicket := range cms.ItemTicketRows {
		if k.CountItem(itemTicket.TicketItemNo) < int(itemTicket.MaxTicketAmount) {
			t.Fatalf(color.Red("no item ticket: %d"), itemTicket.TicketItemNo)
		}
	}

	testRoulettePack := cms.RoulettePackArr[0]
	rouletteTicket := myCheckIn.MapByItemTicket[testRoulettePack.ContentTicketNo]
	if rouletteTicket == nil {
		t.Fatalf(color.Red("no roulette ticket: %d"), testRoulettePack.ContentTicketNo)
	}
	if rouletteTicket.Item.Amount != int(rouletteTicket.Row.MaxTicketAmount) {
		t.Fatalf(color.Red("invalid roulette ticket amount: %d"), rouletteTicket.Item.Amount)
	}

	interval := time.Since(startTime) + (time.Duration(status.NextCheckInSec+1) * time.Second)
	if interval < gconf.TimeRewardInterval {
		t.Fatalf(color.Red("invalid next checkin: %v"), status.NextCheckInSec)
	}

	testPack := cms.DailyRewardPackArr[0]
	testDay := myCheckIn.MapByDaily[testPack.No]
	if testDay == nil {
		t.Fatalf(color.Red("no test pack: %d"), testPack.No)
	}
	if testDay.CheckInStep != 1 {
		t.Fatalf(color.Red("invalid checkin step: %d"), testDay.CheckInStep)
	}
	if testDay.RewardedStep != 0 {
		t.Fatalf(color.Red("invalid rewarded step: %d"), testDay.RewardedStep)
	}

	maxStep := len(testPack.DailyRewardNoRows)

	// test one more check-in has no effect
	for i := testDay.CheckInStep; i <= maxStep; i++ {
		world.IncResetCounter(cms.ResetContentCheckInDaily)
		k.ContinueOnNoError(func() { k.CheckInStatus() })
	}
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("checkin status failed: %v"), k.GetLastErr())
	}
	myCheckIn = k.GetCheckIn()
	testDay = myCheckIn.MapByDaily[testPack.No]
	if testDay.CheckInStep != maxStep {
		t.Fatalf(color.Red("invalid checkin step: %d"), testDay.CheckInStep)
	}

	rewardItems := make(map[cms.FItemNo]int)
	for _, row := range testPack.DailyRewardNoRows {
		rewardItems[row.ItemNo] += int(row.Amount)
	}
	k.ContinueOnNoError(func() { k.CheckInGetDailyReward(testPack.No) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("checkin get daily reward failed: %v"), k.GetLastErr())
	}
	if testDay.RewardedStep != maxStep {
		t.Fatalf(color.Red("invalid rewarded step: %d"), testDay.RewardedStep)
	}
	for no, amount := range rewardItems {
		if k.CountItem(no) < amount {
			t.Fatalf(color.Red("invalid item count: %d"), no)
		}
	}

	// cycle check-in
	world.IncResetCounter(cms.ResetContentCheckInDaily)
	k.ContinueOnNoError(func() { k.CheckInStatus() })
	myCheckIn = k.GetCheckIn()
	nextTestPack := cms.GetNextDailyRewardPackRow(testPack)
	testDay = myCheckIn.MapByDaily[nextTestPack.No]
	if testDay.CheckInStep != 1 {
		t.Fatalf(color.Red("invalid checkin step: %d"), testDay.CheckInStep)
	}
	if testDay.RewardedStep != 0 {
		t.Fatalf(color.Red("invalid rewarded step: %d"), testDay.RewardedStep)
	}
}

// go test . -v -run ^TestOnlineCheckIn$ -long
func TestOnlineCheckIn(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	const rewardIntervalSec = 3
	const rewardMaxCount = 3
	const rewardBonusCount = 2
	const rewardMaxWithBonusCount = rewardMaxCount + rewardBonusCount
	const rewardMaxDurationSec = rewardIntervalSec * rewardMaxCount
	const rewardBonusSec = rewardIntervalSec * rewardBonusCount

	offlinePackRow := cms.OfflineRewardPackRows[0]
	onlinePackRow := cms.OnlineRewardPackRows[0]
	onlinePackNo := onlinePackRow.No
	ticketNo := cms.OnlineRewardPackRows[0].ContentTicketNo

	oldOnlineMaxDuration := onlinePackRow.MaxDuration
	onlinePackRow.MaxDuration = rewardMaxDurationSec

	trRow := cms.DgTrainingArr[0]
	oldTrRowCopied := *trRow
	trRow.Attribute = cms.HeroStatTypeNone
	trRow.ContentAttribute = cms.ContentStatTypeOnlineMaxTime
	trRow.Value2 = rewardBonusSec
	trRow.IncreaseAmount2 = rewardIntervalSec

	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	gconf.TimeRewardIntervalSec = rewardIntervalSec
	gconf.TimeRewardInterval = rewardIntervalSec * time.Second

	gconf.CheatBypassConsumeAd.Store(true)

	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
		gconf.TimeRewardIntervalSec = int(cms.TimeRewardIntervalSec)
		gconf.TimeRewardInterval = time.Duration(cms.TimeRewardIntervalSec) * time.Second
		onlinePackRow.MaxDuration = oldOnlineMaxDuration
		*trRow = oldTrRowCopied
		gconf.CheatBypassConsumeAd.Store(false)
	}()

	t.Logf("%v login start", nowString())
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	t.Logf("%v login done, cheating dark lv to 10", nowString())
	k.CheatDarkLvUp(10)
	k.ContinueOnNoError(func() {
		kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(cms.TrainingAntPackNo))
	})
	k.Logout()
	interval := gconf.TimeRewardInterval * 2
	t.Logf("%v logout done, sleeping 2 intervals %v", nowString(), interval)
	time.Sleep(interval)

	k, err = prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("clone %v"), err)
	}

	t.Logf("%v login done", nowString())

	status := k.GetLastCheckInStatus()
	if len(status.Online[0].DisplayItems) != 0 {
		t.Fatalf(color.Red("online rewards should be 0: %v %v"), len(status.Online),
			nowString())
	}
	if status.Offline.Packs[0].DurationSec != int32(rewardIntervalSec*2) {
		t.Fatalf(color.Red("offline reward duration: %d"), status.Offline.Packs[0].DurationSec)
	}
	if len(status.Offline.ItemDiff) == 0 {
		t.Fatal(color.Red("offline reward items should be more than 0"))
	}
	if status.NextCheckInSec < rewardIntervalSec-1 {
		t.Fatalf(color.Red("next checkin: %d"), status.NextCheckInSec)
	}

	myCheckIn := k.GetCheckIn()

	t.Run("online-check-in-series", func(t *testing.T) {
		testOnlineCheckInSeries(t, k, rewardMaxCount+2, rewardMaxCount,
			rewardIntervalSec)
	})

	prevOnline := myCheckIn.MapByOnline[onlinePackNo]

	k.Logout()
	interval = gconf.TimeRewardInterval * 3
	t.Logf("%v logout done, sleeping 3 intervals %v", nowString(), interval)
	time.Sleep(interval)

	k, err = prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("clone %v"), err)
	}

	t.Logf("%v login done", nowString())

	myCheckIn = k.GetCheckIn()
	status = k.GetLastCheckInStatus()
	if status.Offline.Packs[0].DurationSec != int32(rewardIntervalSec*3) {
		t.Fatalf(color.Red("offline reward duration: %d"), status.Offline.Packs[0].DurationSec)
	}

	if status.Offline.Packs[0].MaxDurationSec < status.Offline.Packs[0].DurationSec {
		t.Fatalf(color.Red("offline reward max duration: %d"), status.Offline.Packs[0].MaxDurationSec)
	}

	curOnline := myCheckIn.MapByOnline[onlinePackNo]
	if !maps.EqualFunc(prevOnline.AccItems, curOnline.AccItems,
		func(v1 *gconf.FItem, v2 *gconf.FItem) bool {
			return v1.Row.No == v2.Row.No && v1.Amount == v2.Amount
		}) {
		t.Fatalf(color.Red("online rewards should be equal after logout\n %v\n %v"),
			prevOnline.AccItems, curOnline.AccItems)
	}

	t.Logf("%v getting online reward", nowString())
	k.CheckInGetOnlineReward(onlinePackNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("online reward get failed: %v"), k.GetLastErr())
	}
	if curOnline.AccCount != 0 || curOnline.RewardCount != rewardMaxCount {
		t.Fatalf(color.Red("online reward count: %d %d %d"),
			curOnline.AccCount, curOnline.RewardCount, rewardMaxCount)
	}

	t.Logf("%v: training to increase online reward max time", nowString())
	if err := instantFinishDgTraining(trRow, 1, k); err != nil {
		t.Fatalf(color.Red("training failed: %v"), err)
	}

	t.Run("online-check-in-series2", func(t *testing.T) {
		testOnlineCheckInSeries(t, k, rewardMaxWithBonusCount+2, rewardMaxWithBonusCount,
			rewardIntervalSec)
	})

	curOnline = myCheckIn.MapByOnline[onlinePackNo]

	t.Logf("%v getting online reward", nowString())
	k.CheckInGetOnlineReward(onlinePackNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("online reward get failed: %v"), k.GetLastErr())
	}
	if curOnline.AccCount != 0 || curOnline.RewardCount != rewardMaxWithBonusCount {
		t.Fatalf(color.Red("online reward count: %d %d %d"),
			curOnline.AccCount, curOnline.RewardCount, rewardMaxWithBonusCount)
	}

	t.Logf("%v getting online ad reward", nowString())
	k.CheckInGetOnlineAdReward(onlinePackNo, ticketNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("online ad reward get failed: %v"), k.GetLastErr())
	}

	adTicket := genv.GetAdTicket(myCheckIn, ticketNo)
	if adTicket.Amount != int(adTicket.Row.MaxTicketAmount-1) {
		t.Fatalf(color.Red("ad ticket amount: %d"), adTicket.Amount)
	}

	gconf.CheatBypassTicketWaitTime.Store(true)
	defer gconf.CheatBypassTicketWaitTime.Store(false)

	maxTry := adTicket.Amount
	for i := 0; i < maxTry; i++ {
		k.CheckInGetOnlineAdReward(onlinePackNo, ticketNo)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("online reward ad get failed: %v"), k.GetLastErr())
		}
		if adTicket.Amount != maxTry-1-i {
			t.Fatalf(color.Red("ad ticket amount: %d"), adTicket.Amount)
		}
	}

	t.Logf("ad ticket consumed all: %d, will reset", adTicket.Amount)

	world.IncResetCounter(cms.ResetContentTicketDaily)

	k.CheckInGetOfflineAdReward(offlinePackRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("offline ad reward get failed: %v"), k.GetLastErr())
	}
	offTicket := genv.GetAdTicket(myCheckIn, offlinePackRow.ContentTicketNo)
	if offTicket.Amount != int(offTicket.Row.MaxTicketAmount-1) {
		t.Fatalf(color.Red("offline ad ticket amount: %d"), offTicket.Amount)
	}
	t.Logf("%v offline ad reward done", nowString())

	testRoulettePack := cms.RoulettePackArr[0]
	kaiju.CheatToUnlock(k, testRoulettePack.UnlockNoRow)
	rouletteTicket := myCheckIn.MapByItemTicket[testRoulettePack.ContentTicketNo]
	if rouletteTicket == nil {
		t.Fatalf(color.Red("no roulette ticket: %d"), testRoulettePack.ContentTicketNo)
	}

	for i := 0; i < int(rouletteTicket.Row.MaxTicketAmount); i++ {
		k.CheckInSpinRoulette(testRoulettePack.No)
		if rouletteTicket.Item.Amount != int(rouletteTicket.Row.MaxTicketAmount)-1-i {
			t.Fatalf(color.Red("roulette ticket amount: %d"), rouletteTicket.Item.Amount)
		}
		t.Logf("%v roulette done %d", nowString(), i+1)
	}

	t.Logf("roulette ticket consumed all: %d, will reset", rouletteTicket.Item.Amount)

	world.IncResetCounter(cms.ResetContentTicketDaily)

	for i := 0; i < int(rouletteTicket.Row.MaxTicketAmount); i++ {
		k.CheckInSpinRoulette(testRoulettePack.No)
		if rouletteTicket.Item.Amount != int(rouletteTicket.Row.MaxTicketAmount)-1-i {
			t.Fatalf(color.Red("roulette ticket amount: %d"), rouletteTicket.Item.Amount)
		}
		t.Logf("%v roulette done %d", nowString(), i+1)
	}
}

func testOnlineCheckInSeries(t *testing.T, k *kaiju.FKaiju,
	tryRewardCount, maxRewardCount, intervalSec int) {

	onlinePackNo := cms.OnlineRewardPackRows[0].No
	prevRewardCount := 0
	myCheckIn := k.GetCheckIn()
	status := k.GetLastCheckInStatus()

	for i := 0; i < tryRewardCount; i++ {
		t.Logf("%v %d/%d sleeping 1 interval for %d sec", nowString(), i+1, tryRewardCount,
			status.NextCheckInSec)

		sleepSeconds(status.NextCheckInSec)
		k.CheckInStatus()
		status = k.GetLastCheckInStatus()
		online := myCheckIn.MapByOnline[onlinePackNo]

		if online.MaxDurationSec != maxRewardCount*intervalSec {
			t.Fatalf(color.Red("online reward max duration: %d"), online.MaxDurationSec)
		}

		if i < maxRewardCount {
			curRewardCount := countItemMap(online.AccItems)
			if curRewardCount <= prevRewardCount {
				t.Fatalf(color.Red("online rewards should be more than %d: %v"),
					prevRewardCount, curRewardCount)
			}

			if online.AccCount != (i + 1) {
				t.Fatalf(color.Red("online reward count %d: %d"), i+1, online.AccCount)
			}

			prevRewardCount = curRewardCount
		} else {
			if online.AccCount != maxRewardCount {
				t.Fatalf(color.Red("online reward count limit %d: %d"), i+1, online.AccCount)
			}
		}
	}
}

func testMonDropByAdv(t *testing.T, k *kaiju.FKaiju, curStage *cms.FAdvStageRow) {
	userId := k.UserId()

	myAdv := &genv.FAdv{
		FAdvCommon: genv.FAdvCommon{
			Difficulty:       1,
			CurrentStageRow:  curStage,
			CurrentStageTime: timeop.UnixSecNow(),
			CurrentStageRng:  random.NewUnlocked(),
		},
	}

	// Prepare reward
	yard := wmon.TestSpawnForStageByAdv(myAdv, k.Store().User, k.Store().Inven)
	if yard.Err != nil {
		t.Fatalf("stage %d: %v", myAdv.CurrentStageRow.No, yard.Err)
	}
	if len(yard.SpawnWaves) == 0 {
		t.Fatalf("stage %d: empty spawn", myAdv.CurrentStageRow.No)
	}

	records := make([]co.FWaveRecord, len(yard.SpawnWaves))
	if err := world.ValidateWaveRecord(yard.SpawnWaves, records); err != nil {
		t.Fatal(color.Red("Wave record validation failed"))
	}

	beforeTotal := k.CountTotalItems()

	dropTotal := 0
	skpTargetFound := false
	for i, wave := range yard.SpawnWaves {
		for j, mon := range wave.Monsters {
			if len(mon.Drop.Items) > 0 && skpTargetFound == false {
				records[i].IsWin = make([]bool, len(wave.Monsters))
				for k := range records[i].IsWin {
					records[i].IsWin[k] = true
				}
				records[i].IsWin[j] = false
				skpTargetFound = true
				continue
			}
			for _, item := range mon.Drop.Items {
				dropTotal += int(item.Amount)
			}
		}
	}

	inven := k.GetInven()
	killInfo := world.ProcKill(k, cms.QuestDomainDgAnt, yard.SpawnWaves, records, random.NewUnlocked())
	itemDiff := killInfo.ItemDiff
	if len(itemDiff.OverflowItems) != 0 {
		t.Fatalf("Failed items: %v", itemDiff.OverflowItems)
	}

	if err := wdb.SaveInventory(userId, itemDiff); err != nil {
		t.Fatalf("Saving item diff failed: %v", err)
	}

	witem.ApplyToInventory(k, itemDiff)
	if len(itemDiff.OverflowItems) != 0 {
		t.Fatalf("Failed items: %v", itemDiff.OverflowItems)
	}

	afterTotal := k.CountTotalItems()

	if afterTotal != beforeTotal+dropTotal {
		t.Fatalf(color.Red("inven item count unexpected: %d != %d + drop(%d)"), afterTotal, beforeTotal, dropTotal)
	}

	// Load inventory
	inven2, err := witem.LoadInventory(userId)
	if errors.Is(err, sql.ErrNoRows) {
		t.Fatalf("Loading inventory unexpected")
	}
	if err != nil {
		t.Fatalf("Loading inventory failed")
	}

	// Check Items
	if len(inven.MapByItemId) != len(inven2.MapByItemId) {
		t.Fatalf("The number of saved ItemId mismatches that of loaded one: %d %d %d",
			len(inven.MapByItemId), len(inven2.MapByItemId), killInfo.ItemDiff.OkCount)
	}
	for key, val := range inven.MapByItemId {
		val2 := inven2.MapByItemId[key]
		if val2 == nil {
			t.Fatalf("No corresponding ItemId exists")
		}
		if val.GetRow() != val2.GetRow() || val.GetAmount() != val2.GetAmount() {
			t.Fatalf("Loaded item mismatches")
		}
	}
	// Check Vaults
	if len(inven.MapByItemNo) != len(inven2.MapByItemNo) {
		t.Fatalf("The number of saved ItemNo mismatches that of loaded one")
	}
	for key, val := range inven.MapByItemNo {
		val2 := inven2.MapByItemNo[key]
		if val.GetRow() != val2.GetRow() || val.GetAmount() != val2.GetAmount() {
			t.Fatalf("Saved and loaded items are not equal")
		}
	}
}

func testUniqueItemValid(t *testing.T, k *kaiju.FKaiju) {
	// checks the unique items of test account
	// assumption: fresh new account acquired all unique items
	// so all the unique items are in effect, no expired items(for tc, sp)
	myInven := k.GetInven()
	for _, ig := range myInven.MapByItemNo {
		if !cms.IsUniqueType(ig.GetRow().ItemType) {
			continue
		}

		ug := ig.ToUniqueGroup()
		if len(ug.Items) == 0 {
			continue
		}

		t.Logf("unique item %d: type %v amount %d", ug.Row.No, ug.Row.ItemType, len(ug.Items))

		switch ug.Row.ItemType {
		case cms.ItemTypeMaseki:
			for _, item := range ug.Items {
				opt := item.OptObj.(*co.FUniqueItemOptMs)
				optionRow := cms.GetMasekiOptionByItemGrade(ug.Row.ItemGrade)
				if len(opt.Native) != int(optionRow.OptionCount) {
					t.Fatalf(color.Red("unique item %d: %s OptionCount mismatch: %d != %d"), ug.Row.No,
						ug.Row.ItemType.String(), len(opt.Native), optionRow.OptionCount)
				}
				if len(opt.Bonus) != int(optionRow.OptionCount2) {
					t.Fatalf(color.Red("unique item %d: %s OptionCount2 mismatch: %d != %d"), ug.Row.No,
						ug.Row.ItemType.String(), len(opt.Bonus), optionRow.OptionCount2)
				}
			}

		case cms.ItemTypePermContract:
			// check only one item exists
			if len(ug.Items) != 1 {
				t.Fatalf(color.Red("unique item %d: %s more than one item exists"), ug.Row.No,
					ug.Row.ItemType.String())
			}
		case cms.ItemTypeDailyContract:
			fallthrough
		case cms.ItemTypeWeeklyContract:
			fallthrough
		case cms.ItemTypeMonthlyContract:
			minUs := timeop.ReasonableEndDate.Unix()
			maxUs := cms.DateTimeZeroUs
			for _, item := range ug.Items {
				tc := item.OptObj.(*co.FUniqueItemOptTc)
				minUs = num.Min(minUs, int64(tc.StartUs))
				maxUs = num.Max(maxUs, int64(tc.EndUs))
			}
			count := (maxUs - minUs) / cms.GetTimeContractDurationSec(ug.Row.ItemType)
			if count != int64(len(ug.Items)) {
				t.Fatalf(color.Red("unique item %d: %s count mismatch: %d != %d"), ug.Row.No,
					ug.Row.ItemType.String(), count, len(ug.Items))
			}
			minTime := time.Unix(minUs, 0)
			maxTime := time.Unix(maxUs, 0)
			now := time.Now()
			if now.Before(minTime) || now.After(maxTime) {
				t.Fatalf(color.Red("unique item %d: %s time mismatch: %v %v %v"), ug.Row.No,
					ug.Row.ItemType.String(), minTime, maxTime, now)
			}
		case cms.ItemTypeSeasonPass:
			if len(ug.Items) != 1 {
				t.Fatalf(color.Red("unique item %d: %s more than one item exists"), ug.Row.No,
					ug.Row.ItemType.String())
			}
			var item *genv.FUniqueItem
			for _, entry := range ug.Items {
				item = entry
				break
			}

			sp := item.OptObj.(*co.FUniqueItemOptSp)
			startTime := time.Unix(int64(sp.StartUs), 0)
			now := time.Now()
			if now.Before(startTime) {
				t.Fatalf(color.Red("unique item %d: %s time mismatch: %v %v"), ug.Row.No,
					ug.Row.ItemType.String(), startTime, now)
			}
			packRow := cms.PassPack[sp.No]
			if cms.IsPassExpiredAt(packRow, startTime) {
				t.Fatalf(color.Red("unique item %d: %s pass expired: %v"), ug.Row.No,
					ug.Row.ItemType.String(), startTime)
			}
		}
	}
}

func getCountOfTimeReward(prev, next time.Time) int {
	return int(next.Sub(prev) / gconf.TimeRewardInterval)
}

func sleepSeconds[T constraints.Integer](sec T) {
	time.Sleep(time.Duration(sec) * time.Second)
}

func countStackDropItems(items []co.FStackDropItem) int {
	total := 0
	for _, item := range items {
		total += int(item.Amount)
	}
	return total
}

func countItemMap(items map[cms.FItemNo]*gconf.FItem) int {
	total := 0
	for _, v := range items {
		total += v.Amount
	}
	return total
}

func sortStackDropItems(items []co.FStackDropItem) {
	slices.SortFunc(items, func(a, b co.FStackDropItem) int {
		return int(a.No - b.No)
	})
}

*/

import (
	"fs1/botm/kaiju"
	"fs1/common/random"
	"testing"
)

func TestItemStatus(t *testing.T) {
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}

	// Use unique account ID to avoid test pollution
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	// First ItemStatus call — for new account, should succeed
	k.ItemStatus()
	if k.GetLastErr() != nil {
		t.Fatalf("ItemStatus failed: %v", k.GetLastErr())
	}

	inven := k.GetInven()
	if inven == nil {
		t.Fatal("inventory is nil after ItemStatus")
	}
	firstCount := len(inven.MapByItemId)
	t.Logf("ItemStatus: %d items in inventory", firstCount)

	// Second call — idempotency check
	k.ItemStatus()
	if k.GetLastErr() != nil {
		t.Fatalf("second ItemStatus failed: %v", k.GetLastErr())
	}
	secondCount := len(k.GetInven().MapByItemId)
	if secondCount != firstCount {
		t.Fatalf("idempotency failed: first=%d second=%d", firstCount, secondCount)
	}
	t.Logf("Idempotency OK: both calls returned %d items", secondCount)
}