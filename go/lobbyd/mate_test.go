package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*

import (
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/world/witem"
	"slices"
	"testing"
)

func TestMateCommonLv(t *testing.T) {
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

	myMateReg := k.Store().MateReg
	if myMateReg.LvRow.Lv != 1 {
		t.Fatal(color.Red("unexpected mate lv"))
	}

	kaiju.CheatToUnlock(k, cms.MateUnlockRow)

	for i, row := range cms.MateLvArr {
		if i == len(cms.MateLvArr)-1 {
			break
		}

		amountBefore := k.CountItem(cms.ItemNoMateExp)
		k.CheatItem(cms.ItemNoMateExp, int(row.Exp))
		k.ContinueOnNoError(func() { k.MateCommonLvUp(false) })
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("mate common lv up: %v"), k.GetLastErr())
		}
		if myMateReg.LvRow.Lv != row.Lv+1 {
			t.Fatal(color.Red("unexpected mate lv"))
		}
		amountAfter := k.CountItem(cms.ItemNoMateExp)
		if amountAfter != amountBefore {
			t.Fatal(color.Red("unexpected mate exp item amount"))
		}
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatal(color.Red("%v"), err)
	}

	myMateReg = k2.Store().MateReg
	if int(myMateReg.LvRow.Lv) != len(cms.MateLvArr) {
		t.Fatal(color.Red("unexpected mate lv"))
	}
	if myMateReg.DuelLv != 1 {
		t.Fatalf(color.Red("unexpected mate duel lv: %d"), myMateReg.DuelLv)
	}
}

func TestMateCommonLvTillEnd(t *testing.T) {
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

	myMateReg := k.Store().MateReg

	kaiju.CheatToUnlock(k, cms.MateUnlockRow)

	row := cms.MateLvArr[len(cms.MateLvArr)/2]

	amountBefore := k.CountItem(cms.ItemNoMateExp)
	k.CheatItem(cms.ItemNoMateExp, int(row.ExpAcc)+1)
	k.ContinueOnNoError(func() { k.MateCommonLvUp(true) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mate common lv up: %v"), k.GetLastErr())
	}
	if myMateReg.LvRow.Lv != row.Lv+1 {
		t.Fatal(color.Red("unexpected mate lv"))
	}
	amountAfter := k.CountItem(cms.ItemNoMateExp)
	if amountAfter != amountBefore+1 {
		t.Fatal(color.Red("unexpected mate exp item amount"))
	}
}

func TestDuelAcademy(t *testing.T) {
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

	myMateReg := k.Store().MateReg
	if myMateReg.LvRow.Lv != 1 {
		t.Fatal(color.Red("unexpected mate lv"))
	}

	kaiju.CheatToUnlock(k, cms.MateUnlockRow)

	for i := 0; i < len(cms.DuelAcademyArr)-1; i++ {
		if i == len(cms.DuelAcademyArr)-1 {
			break
		}

		amountBefore := k.CountItem(cms.DuelAcademyArr[i].ItemNo)
		k.CheatItem(cms.DuelAcademyArr[i].ItemNo, int(cms.DuelAcademyArr[i].ItemAmount))
		k.ContinueOnNoError(func() { k.MateDuelLvUp(false) })
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("mate duel lv up: %v"), k.GetLastErr())
		}
		if myMateReg.DuelLv != i+2 {
			t.Fatal(color.Red("unexpected mate duel lv"))
		}
		amountAfter := k.CountItem(cms.DuelAcademyArr[i].ItemNo)
		if amountAfter != amountBefore {
			t.Fatal(color.Red("unexpected mate duel exp item amount"))
		}
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatal(color.Red("%v"), err)
	}

	myMateReg = k2.Store().MateReg
	if myMateReg.DuelLv != len(cms.DuelAcademyArr) {
		t.Fatal(color.Red("unexpected mate duel lv"))
	}
	if myMateReg.LvRow.Lv != 1 {
		t.Fatalf(color.Red("unexpected mate lv: %d"), myMateReg.DuelLv)
	}
}

func TestDuelAcademyTillEnd(t *testing.T) {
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

	myMateReg := k.Store().MateReg

	kaiju.CheatToUnlock(k, cms.MateUnlockRow)

	costItems := make(map[cms.FItemNo]*gconf.FItem)
	invenItems := make(map[cms.FItemNo]*gconf.FItem)
	lvUpEnd := len(cms.DuelAcademyArr) / 2

	for i := 0; i < lvUpEnd; i++ {
		witem.AddAmountToConfMap(cms.DuelAcademyArr[i].ItemNoRow,
			int(cms.DuelAcademyArr[i].ItemAmount), costItems)
	}

	for _, item := range costItems {
		witem.AddAmountToConfMap(item.Row, k.CountItem(item.Row.No), invenItems)
		k.ContinueOnNoError(func() { k.CheatItem(item.Row.No, int(item.Amount)) })
	}

	k.ContinueOnNoError(func() { k.MateDuelLvUp(true) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mate duel lv up: %v"), k.GetLastErr())
	}
	if myMateReg.DuelLv != lvUpEnd+1 {
		t.Fatal(color.Red("unexpected mate duel lv: %d"), myMateReg.DuelLv)
	}

	for _, item := range invenItems {
		amountAfter := k.CountItem(item.Row.No)
		if amountAfter != int(item.Amount) {
			t.Fatal(color.Red("unexpected mate duel exp item amount"))
		}
	}
}

func TestMatePreset(t *testing.T) {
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

	testMateRow := cms.MateArr[0]

	kaiju.CheatToUnlock(k, cms.MateUnlockRow)
	k.MateSetPresetName(9, "동료9번")
	kaiju.CheatToUnlock(k, cms.MateSlotUnlockRows[1])
	if testMateRow.UnlockNoRow != nil {
		kaiju.CheatToUnlock(k, testMateRow.UnlockNoRow)
	}

	k.ContinueOnNoError(func() { k.CheatItem(testMateRow.MateItemNo, 1) })
	k.ContinueOnNoError(func() { k.MateSetPresetFlag(8, 0) })
	k.ContinueOnNoError(func() {
		girsSlots := []cms.FMateNo{testMateRow.No, 0}
		lordSlots := []cms.FMateNo{0, testMateRow.No}
		k.MateSetPresetSlots(7, girsSlots, lordSlots)
	})
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("set mate preset: %v"), k.GetLastErr())
	}

	myMateReg := k.Store().MateReg
	if myMateReg.Presets[8].Flag != 0 || myMateReg.Presets[9].Name != "동료9번" {
		t.Fatal(color.Red("unexpected mate preset"))
	}
	if myMateReg.Presets[7].GirlSlots[0] != testMateRow.No ||
		myMateReg.Presets[7].LordSlots[1] != testMateRow.No {
		t.Fatal(color.Red("unexpected mate preset slots"))
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatal(color.Red("%v"), err)
	}

	myMateReg = k2.Store().MateReg
	if myMateReg.Presets[8].Flag != 0 || myMateReg.Presets[9].Name != "동료9번" {
		t.Fatal(color.Red("unexpected mate preset"))
	}
	if myMateReg.Presets[7].GirlSlots[0] != testMateRow.No ||
		myMateReg.Presets[7].LordSlots[1] != testMateRow.No {
		t.Fatal(color.Red("unexpected mate preset slots"))
	}
}

func TestMateCos(t *testing.T) {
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

	myMate := k.Store().Inven.MapByMateNo[testMateRow.No]
	if myMate == nil {
		t.Fatal(color.Red("no mate"))
	}

	t.Run("1st", func(t *testing.T) { testBuyAndWearCos(t, k, myMate) })
	t.Run("2nd", func(t *testing.T) { testBuyAndWearCos(t, k, myMate) })

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	myMate2 := k2.Store().Inven.MapByMateNo[testMateRow.No]
	if myMate2 == nil {
		t.Fatal(color.Red("no mate"))
	}
	if myMate.WearingCos != myMate2.WearingCos {
		t.Fatal(color.Red("wearing cos mismatch"))
	}
	if !slices.Equal(myMate.UnlockedCoss, myMate2.UnlockedCoss) {
		t.Fatal(color.Red("unlocked coss mismatch"))
	}
}

func TestMateEnchantWithCommon(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	kaiju.CheatToUnlock(k, cms.MateUnlockRow)

	testMateRow := kaiju.PickMythicMate()
	if testMateRow == nil {
		t.Fatal(color.Red("no mythic mate"))
	}
	const enchantCostSum = 2

	k.CheatItem(testMateRow.MateItemNo, 1)
	k.ContinueOnNoError(func() { k.CheatItem(cms.ItemNoEnchantMythicMate, enchantCostSum) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat item: %v"), k.GetLastErr())
	}

	myMate := k.Store().Inven.MapByMateNo[testMateRow.No]
	if myMate == nil {
		t.Fatal(color.Red("no mate"))
	}

	prevAmount := myMate.Item.Amount

	for range enchantCostSum {
		k.ContinueOnNoError(func() { k.MateEnchant(myMate.No, true) })
	}

	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("enchant mate: %v"), k.GetLastErr())
	}

	if myMate.Item.Amount != prevAmount+enchantCostSum {
		t.Fatal(color.Red("unexpected mate amount: %d"), myMate.Item.Amount)
	}

	countAfter := k.CountItem(cms.ItemNoEnchantMythicMate)
	if countAfter != 0 {
		t.Fatalf("Common item must be all consumed, left: %d", countAfter)
	}
}

func TestMateMisc(t *testing.T) {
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
	enchantCostSum := 0
	maxLvCost := int(testMateRow.MaxLvAfterAmount * 2)

	for lv := 1; lv < int(testMateRow.MaxLv); lv++ {
		enchantCostSum += cms.GetEnchantCost(testMateRow.EquipEnchantPackNoRow, lv)
	}
	k.CheatItem(testMateRow.MateItemNo, 1)
	k.ContinueOnNoError(func() { k.CheatItem(testMateRow.MateItemNo, enchantCostSum+maxLvCost) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat item: %v"), k.GetLastErr())
	}

	myMate := k.Store().Inven.MapByMateNo[testMateRow.No]
	if myMate == nil {
		t.Fatal(color.Red("no mate"))
	}

	k.MateSetPlacement(myMate.No, 1)
	k.ContinueOnNoError(func() { k.MateSetSpCoolSec(myMate.No, 5) })

	for lv := myMate.Item.Lv; lv < int(testMateRow.MaxLv); lv++ {
		k.ContinueOnNoError(func() { k.MateEnchant(myMate.No, false) })
	}

	k.ContinueOnNoError(func() { k.MateEnchantMaxLv(myMate.No) })

	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("set placement or sp cool sec: %v"), k.GetLastErr())
	}

	if myMate.Placement != 1 || myMate.SpCoolSec != 5 {
		t.Fatal(color.Red("unexpected placement or sp cool sec"))
	}

	if myMate.Item.Lv != int(testMateRow.MaxLv) {
		t.Fatal(color.Red("unexpected mate lv"))
	}

	if k.CountItem(testMateRow.MaxLvAfterBonusItemNo) < int(testMateRow.MaxLvAfterBonusItemAmount)*2 {
		t.Fatal(color.Red("unexpected max lv after bonus item"))
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	myMate2 := k2.Store().Inven.MapByMateNo[testMateRow.No]
	if myMate2.Placement != myMate.Placement || myMate2.SpCoolSec != myMate.SpCoolSec {
		t.Fatal(color.Red("placement or sp cool sec mismatch"))
	}
}

func TestMateSkill(t *testing.T) {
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

	for i := range cms.MateSkillArr {
		costItemRow, costItemAmount := cms.GetLearnMateSkillCost(i)
		k.ContinueOnNoError(func() { k.CheatItem(costItemRow.No, int(costItemAmount)) })
		k.ContinueOnNoError(func() { k.MateLearnSkill() })
	}

	if err := k.GetLastErr(); err != nil {
		t.Fatalf(color.Red("learn skill: %v"), err)
	}

	for _, row := range cms.MateSkillArr {
		_, ok := k.Store().Inven.MapByMateSkillNo[row.No]
		if !ok {
			t.Fatal(color.Red("skill not learned"))
		}
	}

	testSkillItems := []*genv.FStackItem{}
	for _, sitem := range k.Store().Inven.MapByMateSkillNo {
		if sitem.Lv != 1 {
			t.Fatal(color.Red("skill lv 0"))
		}
		packRow := sitem.Row.MateSkillNoRow.MateSkillEnchantPackNoRow
		for lv := 1; lv < len(packRow.MateSkillEnchantNoRows); lv++ {
			costItemRow, costItemAmount := cms.GetEnchantMateSkillCost(sitem.Row.MateSkillNoRow, lv)
			k.ContinueOnNoError(func() { k.CheatItem(costItemRow.No, int(costItemAmount)) })
			k.ContinueOnNoError(func() { k.MateEnchantSkill(sitem.Id) })
		}
		testSkillItems = append(testSkillItems, sitem)
		if len(testSkillItems) == 2 {
			break
		}
	}

	if err := k.GetLastErr(); err != nil {
		t.Fatalf(color.Red("enchant skill: %v"), err)
	}

	if len(testSkillItems) < 2 {
		t.Fatal(color.Red("not enough skill items for test"))
	}

	if !cms.IsMateSkillMaxLv(testSkillItems[0].Row.MateSkillNoRow, testSkillItems[0].Lv) {
		t.Fatal(color.Red("skill max lv"))
	}

	testMateRow := cms.MateArr[0]
	k.CheatItem(testMateRow.MateItemNo, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat item: %v"), k.GetLastErr())
	}

	myMate := k.Store().Inven.MapByMateNo[testMateRow.No]
	maxSkillSlots := cms.GetMateSkillSlotMax(testMateRow)

	for i := 0; i < maxSkillSlots; i++ {
		slot, skillRow := kaiju.FindMateSkillToSet(myMate)
		if slot == -1 {
			t.Fatal(color.Red("no skill to set"))
		}
		slotRow := cms.GetMateSkillSlotRow(testMateRow, slot)
		kaiju.CheatToUnlock(k, slotRow.UnlockNoRow)
		k.ContinueOnNoError(func() { k.MateSetSkillSlot(myMate.No, slot, skillRow.No) })
	}

	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("set skill slot: %v"), k.GetLastErr())
	}

	skillSlots := myMate.SkillSlots
	if skillSlots[0].IsInvalid() || skillSlots[1].IsInvalid() {
		t.Fatal(color.Red("unexpected skill slots"))
	}

	normalSkillSlots := kaiju.FindMateNormalSkillSlots(myMate)
	if len(normalSkillSlots) < 2 {
		t.Fatal(color.Red("no two normal skill slots, change test mate"))
	}

	moveSkillNo := myMate.SkillSlots[normalSkillSlots[1]]
	k.MateSetSkillSlot(myMate.No, int32(normalSkillSlots[0]), moveSkillNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("move skill slot: %v"), k.GetLastErr())
	}
	if skillSlots[normalSkillSlots[0]] != moveSkillNo || !skillSlots[normalSkillSlots[1]].IsInvalid() {
		t.Fatal(color.Red("unexpected skill slots after move"))
	}

	k.MateUnsetSkillSlot(myMate.No, int32(normalSkillSlots[0]))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("unset skill slot: %v"), k.GetLastErr())
	}
	if !skillSlots[normalSkillSlots[0]].IsInvalid() {
		t.Fatal(color.Red("unexpected skill slots after unset"))
	}

	k.MateResetSkill(testSkillItems[0].Id)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("reset skill: %v"), k.GetLastErr())
	}
	if testSkillItems[0].Lv != 1 {
		t.Fatal(color.Red("skill lv not reset"))
	}

	k.MateResetSkillAll()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("reset skill all: %v"), k.GetLastErr())
	}

	for _, sitem := range k.Store().Inven.MapByMateSkillNo {
		if sitem.Lv != 1 {
			t.Fatal(color.Red("skill lv not reset"))
		}
	}
}

// go test . -v -run ^TestMateGear -long
func TestMateGear(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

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

	maxLv := len(cms.MateGearLvArr) + 1

	myMate := k.Store().Inven.MapByMateNo[testMateRow.No]

	for slot := range cms.MateGearSlotTypeMax {
		if myMate.GearLvSlots[slot] != 1 {
			t.Fatal(color.Red("unexpected initial gear lv slot"))
		}

		for i := 1; i < maxLv; i++ {
			costRow := cms.MateGearLvArr[myMate.GearLvSlots[slot]-1]
			k.CheatItem(costRow.MaterialItemNo, int(costRow.MaterialItemAmount))
			k.ContinueOnNoError(func() { k.MateEnchantGear(myMate.No, slot, false) })
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("enchant gear slot %d from lv %d: %v"), slot, i, k.GetLastErr())
			}
		}

		if myMate.GearLvSlots[slot] != int32(maxLv) {
			t.Fatal(color.Red("unexpected final gear lv slot"))
		}
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatal(color.Red("%v"), err)
	}

	myMate = k2.Store().Inven.MapByMateNo[testMateRow.No]

	for slot := range cms.MateGearSlotTypeMax {
		if myMate.GearLvSlots[slot] != int32(maxLv) {
			t.Fatal(color.Red("unexpected initial gear lv slot"))
		}

		k2.MateResetGear(myMate.No, slot)
		if k2.GetLastErr() != nil {
			t.Fatalf(color.Red("reset gear slot %d: %v"), slot, k2.GetLastErr())
		}
		if myMate.GearLvSlots[slot] != 1 {
			t.Fatal(color.Red("unexpected gear lv slot after reset"))
		}
	}
}

// go test . -v -run ^TestMateGearTillEnd -long
func TestMateGearTillEnd(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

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

	maxLv := len(cms.MateGearLvArr) + 1

	myMate := k.Store().Inven.MapByMateNo[testMateRow.No]

	for slot := range cms.MateGearSlotTypeMax {
		if myMate.GearLvSlots[slot] != 1 {
			t.Fatal(color.Red("unexpected initial gear lv slot"))
		}

		for i := 1; i < maxLv; i++ {
			costRow := cms.MateGearLvArr[i-1]
			t.Logf("%v cheating item %d amount %d from lv %d", nowString(),
				costRow.MaterialItemNo, costRow.MaterialItemAmount, i)
			k.CheatItem(costRow.MaterialItemNo, int(costRow.MaterialItemAmount))
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("enchant gear slot %d from lv %d: %v"), slot, i, k.GetLastErr())
			}
		}

		k.MateEnchantGear(myMate.No, slot, true)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("enchant gear till end slot %d: %v"), slot, k.GetLastErr())
		}

		if myMate.GearLvSlots[slot] != int32(maxLv) {
			t.Fatalf(color.Red("unexpected final gear lv slot: %d %d: %v"), myMate.GearLvSlots[slot],
				int32(maxLv), k.GetLastErr())
		}
	}
}

// go test . -v -run ^TestMateResetGearAll -long
func TestMateResetGearAll(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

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

	maxLv := len(cms.MateGearLvArr) + 1

	myMate := k.Store().Inven.MapByMateNo[testMateRow.No]

	for slot := range cms.MateGearSlotTypeMax {
		if myMate.GearLvSlots[slot] != 1 {
			t.Fatal(color.Red("unexpected initial gear lv slot"))
		}

		for i := 1; i < maxLv; i++ {
			costRow := cms.MateGearLvArr[myMate.GearLvSlots[slot]-1]
			k.CheatItem(costRow.MaterialItemNo, int(costRow.MaterialItemAmount))
			k.ContinueOnNoError(func() { k.MateEnchantGear(myMate.No, slot, false) })
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("enchant gear slot %d from lv %d: %v"), slot, i, k.GetLastErr())
			}
		}

		if myMate.GearLvSlots[slot] != int32(maxLv) {
			t.Fatal(color.Red("unexpected final gear lv slot"))
		}
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatal(color.Red("%v"), err)
	}

	myMate = k2.Store().Inven.MapByMateNo[testMateRow.No]

	k2.MateResetGearAll()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("reset gear all: %v"), k2.GetLastErr())
	}

	for slot := range cms.MateGearSlotTypeMax {
		if myMate.GearLvSlots[slot] != 1 {
			t.Fatal(color.Red("unexpected gear lv slot after reset"))
		}
	}
}

func testBuyAndWearCos(t *testing.T, k *kaiju.FKaiju, myMate *genv.FMate) {
	testCosRow := kaiju.FindMateCosToBuy(myMate)
	if testCosRow == nil {
		t.Fatal(color.Red("no cos to buy"))
	}

	k.CheatItem(testCosRow.ItemNo, int(testCosRow.Amount))
	k.ContinueOnNoError(func() { k.MateBuyCos(myMate.No, testCosRow.No) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("buy cos: %v"), k.GetLastErr())
	}

	if !myMate.IsUnlockedCos(testCosRow.No) {
		t.Fatal(color.Red("cos not unlocked"))
	}
	if myMate.WearingCos != testCosRow.No {
		t.Fatal(color.Red("unexpected wearing cos"))
	}
}

*/