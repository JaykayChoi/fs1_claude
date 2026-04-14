package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*

import (
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/random"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"testing"
)

func TestFirstSkillRewards(t *testing.T) {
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

	DisableUserInitialItems()
	defer RestoreUserInitialItems()

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.SkillUnlockRow) })

	skillItemNo := cms.SkillItemArr[0].ItemNo
	k.CheatItem(skillItemNo, 1)

	skillItem := k.Store().Inven.MapByItemNo[skillItemNo]
	prevLv := skillItem.ToStackItem().Lv
	ids := make([]cms.FItemId, 0)
	ids = append(ids, skillItem.ToStackItem().Id)

	k.SkillRewards(ids)
	if prevLv == 0 {
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
		}
	} else if k.GetLastErr() == nil {
		t.Fatal(color.Red("requesting equip rewards with level 1 item must be failed"))
	}

	stackItem := k.Store().Inven.MapByItemNo[skillItemNo].ToStackItem()
	if stackItem == nil || stackItem.Lv != 1 {
		t.Fatalf(color.Red("item level %d != 1"), stackItem.Lv)
	}
}

func TestSkillEnchant(t *testing.T) {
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

	DisableUserInitialItems()
	defer RestoreUserInitialItems()

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.SkillUnlockRow) })

	skillItemRow := cms.SkillItemArr[0]
	skillItemNo := skillItemRow.ItemNo

	countBefore := k.CountItem(skillItemNo)
	if countBefore == 0 {
		k.CheatItemLv(skillItemNo, 1, 1)
	}
	countBefore = k.CountItem(skillItemNo)
	if countBefore < 1 {
		t.Fatalf("No skill item is ready.")
	}

	skillItem := k.Store().Inven.MapByItemNo[skillItemNo]
	ids := []cms.FItemId{skillItem.ToStackItem().Id}

	k.SkillEnchant(ids, false)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("Enchant must be failed without cost"))
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	cost := 0
	for _, row := range skillItemRow.EquipEnchantPackNoRow.EquipEnchantNoRows {
		if int(row.EnchantLv) == skillItem.ToStackItem().Lv {
			cost = int(row.Amount)
			break
		}
	}
	k2.CheatItem(skillItemNo, cost)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	countBefore = k2.CountItem(skillItemNo)

	// k2로 로그인을 다시하였으므로 레퍼런스를 다시 가져와야 함
	skillItem = k2.Store().Inven.MapByItemNo[skillItemNo]
	prevLv := skillItem.ToStackItem().Lv

	k2.SkillEnchant(ids, false)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	countAfter := k2.CountItem(skillItemNo)
	if countAfter != countBefore-cost {
		t.Fatal(color.Red("Enchant cost reduction error"))
	}

	stackItem := k2.Store().Inven.MapByItemNo[skillItemNo].ToStackItem()
	if stackItem == nil || stackItem.Lv != prevLv+1 {
		t.Fatalf(color.Red("Item level %d != 1"), stackItem.Lv)
	}
}

func TestSkillEnchantMaxLv(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.SkillUnlockRow) })

	skillItemRow := cms.SkillItemArr[0]
	skillItemNo := skillItemRow.ItemNo
	skillItemAmount := k.CountItem(skillItemNo)
	if skillItemAmount != 1 {
		// to skip first reward
		k.CheatItemLv(skillItemNo, 1-skillItemAmount, 1)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat failed: %v"), k.GetLastErr())
		}
	}

	skillItem := k.Store().Inven.MapByItemNo[skillItemNo]
	if skillItem.ToStackItem().Lv == 0 {
		t.Fatal(color.Red("Item level must be greater than 0"))
	}

	enchantPackRow := skillItemRow.EquipEnchantPackNoRow

	cost := 0
	// Enchant until maxLv - 1
	for i := 0; i < int(skillItemRow.MaxLv); i++ {
		cost += cms.GetEnchantCost(enchantPackRow, i)
	}
	if cost > 0 {
		k.CheatItem(skillItemNo, cost)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat cost failed: %v"), k.GetLastErr())
		}
	}

	ids := []cms.FItemId{skillItem.ToStackItem().Id}

	k.SkillEnchantMaxLv(ids, true)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("MaxLvEnchant with a non-max level must fail."))
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	skillItem = k2.Store().Inven.MapByItemNo[skillItemNo]
	k2.SkillEnchant(ids, true)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}
	if skillItem.ToStackItem().Lv != int(skillItemRow.MaxLv) {
		t.Fatalf(color.Red("Equip level %d != %d"), skillItem.ToStackItem().Lv, int(skillItemRow.MaxLv))
	}

	k2.SkillEnchantMaxLv(ids, true)
	if k2.GetLastErr() == nil {
		t.Fatal(color.Red("MaxLvEnchant must fail with insufficient items."))
	}

	k3, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	skillItem = k3.Store().Inven.MapByItemNo[skillItemNo]

	tryCnt := 2
	if skillItemRow.MaxLvAfterBonusItemNoRow.ItemType == cms.ItemTypeRandomItem {
		tryCnt += int(cms.AllowedEnchantRandItemCnt)/int(skillItemRow.MaxLvAfterBonusItemAmount) + 1
	}
	cheatItemCnt := int(skillItemRow.MaxLvAfterAmount) * tryCnt
	k3.CheatItem(skillItemNo, cheatItemCnt)

	cnt := genv.EstimateAllowedMaxLvSkillEnchantCount(skillItemRow, skillItem.ToStackItem().Amount)
	toBeLeftCnt := skillItem.ToStackItem().Amount - cnt*int(skillItemRow.MaxLvAfterAmount)

	k3.SkillEnchantMaxLv(ids, true)
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k3.GetLastErr())
	}

	leftCnt := skillItem.ToStackItem().Amount
	if leftCnt != toBeLeftCnt {
		t.Fatalf(color.Red("Item count mismatch: %d != %d"), leftCnt, toBeLeftCnt)
	}
}

func TestSetSkillPreset(t *testing.T) {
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

	DisableUserInitialItems()
	defer RestoreUserInitialItems()

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.SkillUnlockRow) })

	skillItem := cms.SkillItemArr[0]
	itemNo := skillItem.ItemNo
	k.CheatItem(itemNo, 1)

	reqSkillPreset := co.FSkillPreset{
		Preset: int32(101),
		Slots:  []cms.FSkillItemNo{0, 0, skillItem.No, 0, 0, 0},
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.SkillSlotUnlockRows[2]) })

	k.SkillSetSkillPreset(reqSkillPreset)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	skillPreset := (*k.Store().User.SkillPresets)[reqSkillPreset.Preset]
	resSlotVal := skillPreset.Slots[2]
	if resSlotVal != skillItem.No {
		t.Fatalf(color.Red("slot update failed: %d != %d"), int(resSlotVal), int(skillItem.No))
	}
}

func TestSetSkillPresetName(t *testing.T) {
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

	DisableUserInitialItems()
	defer RestoreUserInitialItems()

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.SkillUnlockRow) })
	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.SkillSlotUnlockRows[0]) })

	skillItem := cms.SkillItemArr[0]
	itemNo := skillItem.ItemNo
	k.CheatItem(itemNo, 1)

	reqSkillPreset := co.FSkillPreset{
		Preset: int32(101),
		Slots:  []cms.FSkillItemNo{skillItem.No, 0, 0, 0, 0, 0},
	}

	k.SkillSetSkillPreset(reqSkillPreset)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	reqName := "blabla"
	k.SkillSetPresetName(reqSkillPreset.Preset, reqName)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	skillPreset := (*k.Store().User.SkillPresets)[reqSkillPreset.Preset]
	if reqName != skillPreset.Name {
		t.Fatalf(color.Red("slot preset name mismatch: %s != %s"), reqName, skillPreset.Name)
	}

	k.SkillUnsetPresetName(reqSkillPreset.Preset)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	if skillPreset.Name != "" {
		t.Fatal(color.Red("slot preset name is not cleared"))
	}
}

*/