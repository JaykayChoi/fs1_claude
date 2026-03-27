package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/random"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/world"
	"testing"
)

func TestEquip(t *testing.T) {
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	DisableHeroInitialItems()
	defer RestoreHeroInitialItems()

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	myHero := k.Store().Hero
	if myHero.TalentStatus.TalentCandi != nil {
		t.Fatal(color.Red("Talent candidate must be null"))
	}

	if myHero.Equip.EquipSlot[cms.EquipSlotTypeWeaponM].EffectNo != world.MagicDefaultEquip.No {
		t.Fatal((color.Red("No effect magicDefaultEquip found in the equipment")))
	}
	if myHero.Equip.EquipSlot[cms.EquipSlotTypeWeaponM].LookNo != world.MagicDefaultEquip.No {
		t.Fatal((color.Red("No look magicDefaultEquip found in the equipment")))
	}

	if myHero.Equip.EquipSlot[cms.EquipSlotTypeWeaponP].EffectNo != world.PhysicalDefaultEquip.No {
		t.Fatal((color.Red("No effect physicalDefaultEquip found in the equipment")))
	}
	if myHero.Equip.EquipSlot[cms.EquipSlotTypeWeaponP].LookNo != world.PhysicalDefaultEquip.No {
		t.Fatal((color.Red("No look physicalDefaultEquip found in the equipment")))
	}

	if len(myHero.CpContents) == 0 {
		t.Fatal(color.Red("No combat preset contents"))
	}
	for i, v := range myHero.CpContents {
		if v != 0 {
			t.Fatalf(color.Red("Initially selected combat preset %v must be 0"), cms.ECpContent(i))
		}
	}
	cp0 := &myHero.CombatPreset.Entries[0]
	if cp0.SubPresets[cms.CpSubTypeGirlWeaponLook] != int32(world.MagicDefaultEquip.No) {
		t.Fatal(color.Red("Initially selected equip look 0 must match equip"))
	}
	if cp0.SubPresets[cms.CpSubTypeLordWeaponLook] != int32(world.PhysicalDefaultEquip.No) {
		t.Fatal(color.Red("Initially selected equip look 1 must match equip"))
	}

	magicDefaultEquipItemCnt := k.CountItem(world.MagicDefaultEquip.ItemNo)
	physicalDefaultEquipItemCnt := k.CountItem(world.PhysicalDefaultEquip.ItemNo)

	if magicDefaultEquipItemCnt != 1 {
		t.Fatal((color.Red("No magicDefaultEquipItem found in the inventory")))
	}

	if physicalDefaultEquipItemCnt != 1 {
		t.Fatal((color.Red("No physicalDefaultEquipItem found in the inventory")))
	}
}

func TestFirstEquipRewards(t *testing.T) {
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	DisableHeroInitialItems()
	defer RestoreHeroInitialItems()

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	equipItemNo := cms.EquipArr[0].ItemNo

	countBefore := k.CountItem(equipItemNo)
	k.CheatItem(equipItemNo, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item dec req failed: %v"), k.GetLastErr())
	}
	countAfter := k.CountItem(equipItemNo)
	if countAfter != countBefore+1 {
		t.Fatalf(color.Red("cheat/item dec unexpected: %v"), k.GetLastErr())
	}

	equipItem := k.Store().Inven.MapByItemNo[equipItemNo]
	prevLv := equipItem.ToStackItem().Lv
	ids := make([]cms.FItemId, 0, 1)
	ids = append(ids, equipItem.ToStackItem().Id)

	k.EquipRewards(ids)
	if prevLv == 0 {
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
		}
	} else {
		if k.GetLastErr() == nil {
			t.Fatal(color.Red("requesting equip rewards with level 1 item must be failed"))
		}
	}

	stackItem := k.Store().Inven.MapByItemNo[equipItemNo].ToStackItem()
	if stackItem != nil {
		if stackItem.Lv != 1 {
			t.Fatalf(color.Red("item level %d != 1"), stackItem.Lv)
		}
	}
}

func TestEquipEnchant(t *testing.T) {
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	DisableHeroInitialItems()
	defer RestoreHeroInitialItems()

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	equipRow := cms.EquipArr[0]
	equipItemNo := equipRow.ItemNo

	countBefore := k.CountItem(equipItemNo)
	if countBefore == 0 {
		k.CheatItemLv(equipItemNo, 1, 1)
	}
	countBefore = k.CountItem(equipItemNo)
	if countBefore < 1 {
		t.Fatalf("No equip item is ready.")
	}

	equipItem := k.Store().Inven.MapByItemNo[equipItemNo]
	ids := []cms.FItemId{equipItem.ToStackItem().Id}

	k.EquipEnchant(ids, false)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("Enchant must be failed without cost"))
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	cost := 0
	for _, row := range equipRow.EquipEnchantPackNoRow.EquipEnchantNoRows {
		if int(row.EnchantLv) == equipItem.ToStackItem().Lv {
			cost = int(row.Amount)
			break
		}
	}
	k2.CheatItem(equipItemNo, cost)
	countBefore = k2.CountItem(equipItemNo)
	if countBefore != cost+1 {
		t.Fatalf("Equip count must be %d", cost+1)
	}

	prevLv := equipItem.ToStackItem().Lv

	k2.EquipEnchant(ids, false)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	countAfter := k2.CountItem(equipItemNo)
	if countAfter != 1 {
		t.Fatal(color.Red("Enchant cost reduction error"))
	}

	stackItem := k2.Store().Inven.MapByItemNo[equipItemNo].ToStackItem()
	if stackItem != nil {
		if stackItem.Lv != prevLv+1 {
			t.Fatalf(color.Red("Item level %d != 1"), stackItem.Lv)
		}
	}
}

func TestEquipEnchantWithCommon(t *testing.T) {
	DisableHeroInitialItems()
	defer RestoreHeroInitialItems()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	equipRow := kaiju.PickAncientDivineWeaponM()
	if equipRow == nil {
		t.Fatal("No divine weaponM equip row")
	}
	equipItemNo := equipRow.ItemNo

	k.CheatItemLv(equipItemNo, 1, 1)
	countBefore := k.CountItem(equipItemNo)
	if countBefore < 1 {
		t.Fatalf("No equip item is ready.")
	}

	equipItem := k.Store().Inven.MapByItemNo[equipItemNo]
	id := equipItem.ToStackItem().Id

	k.EquipEnchantWithCommon(id)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("Enchant must be failed without cost"))
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k2.CheatItem(cms.ItemNoEnchantDivineWeapon, 1)

	countBefore = k2.CountItem(cms.ItemNoEnchantDivineWeapon)
	if countBefore != 1 {
		t.Fatalf("Common item count must be %d", 1)
	}

	prevEquipAmount := equipItem.ToStackItem().Amount

	k2.EquipEnchantWithCommon(id)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	stackItem := k2.Store().Inven.MapByItemNo[equipItemNo].ToStackItem()
	if stackItem.Amount != prevEquipAmount+1 {
		t.Fatalf(color.Red("Unexpected item amount %d"), stackItem.Amount)
	}

	countAfter := k2.CountItem(cms.ItemNoEnchantDivineWeapon)
	if countAfter != 0 {
		t.Fatalf("Common item must be all consumed, left: %d", countAfter)
	}
}

func TestEquipEnchantMaxLv(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	equipRow := cms.EquipArr[0]
	equipItemNo := equipRow.ItemNo
	equipItemAmount := k.CountItem(equipItemNo)
	if equipItemAmount != 1 {
		k.CheatItem(equipItemNo, 1-k.CountItem(equipItemNo))
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat failed: %v"), k.GetLastErr())
		}
	}

	equipItem := k.Store().Inven.MapByItemNo[equipItemNo]
	enchantPackRow := equipRow.EquipEnchantPackNoRow

	cost := 0
	// Enchant until maxLv - 1
	for i := 0; i < int(equipRow.MaxLv); i++ {
		cost += cms.GetEnchantCost(enchantPackRow, i)
	}
	if cost > 0 {
		k.CheatItem(equipItemNo, cost)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat cost failed: %v"), k.GetLastErr())
		}
	}

	ids := []cms.FItemId{equipItem.ToStackItem().Id}

	k.EquipEnchantMaxLv(ids, true)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("MaxLvEnchant with a non-max level must fail."))
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	equipItem = k2.Store().Inven.MapByItemNo[equipItemNo]
	k2.EquipEnchant(ids, true)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}
	if equipItem.ToStackItem().Lv != int(equipRow.MaxLv) {
		t.Fatalf(color.Red("Equip level %d != %d"), equipItem.ToStackItem().Lv, int(equipRow.MaxLv))
	}

	k2.EquipEnchantMaxLv(ids, true)
	if k2.GetLastErr() == nil {
		t.Fatal(color.Red("MaxLvEnchant must fail with insufficient items."))
	}

	k3, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	equipItem = k3.Store().Inven.MapByItemNo[equipItemNo]

	tryCnt := 2
	if equipRow.MaxLvAfterBonusItemNoRow.ItemType == cms.ItemTypeRandomItem {
		tryCnt += int(cms.AllowedEnchantRandItemCnt)/int(equipRow.MaxLvAfterBonusItemAmount) + 1
	}
	cheatItemCnt := int(equipRow.MaxLvAfterAmount) * tryCnt
	k3.CheatItem(equipItemNo, cheatItemCnt)

	cnt := genv.EstimateAllowedMaxLvEquipEnchantCount(equipRow, equipItem.ToStackItem().Amount)
	toBeLeftCnt := equipItem.ToStackItem().Amount - cnt*int(equipRow.MaxLvAfterAmount)

	k3.EquipEnchantMaxLv(ids, true)
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k3.GetLastErr())
	}

	leftCnt := equipItem.ToStackItem().Amount
	if leftCnt != toBeLeftCnt {
		t.Fatalf(color.Red("Item count mismatch: %d != %d"), leftCnt, toBeLeftCnt)
	}
}
*/
