package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/proto/co"
	"testing"
)

func TestHero(t *testing.T) {
	accountId, userId, _ := createTestAccount()

	if !gKeepTestDb {
		defer removeTestAccount(accountId, userId)
	}

	testHero(t, userId)
	testTalent(t, userId)
	testEquip(t, userId)
}

func testHero(t *testing.T, userId cms.FUserId) {
	// Attempt to retrieve the hero for the specified userId
	_, err := wdb.GetUser(userId)

	// Check if the error indicates no rows found
	if !errors.Is(err, sql.ErrNoRows) {
		t.Fatalf("Expected 'no rows found' error, got: %v", err)
	}

	// If no hero exists, proceed to create a new hero
	err = wdb.CreateHero(userId)
	if err != nil {
		t.Fatalf("Failed to create Hero: %v", err)
	}

	// Verify that the hero was correctly loaded
	myHero, err := wdb.GetUser(userId)
	if err != nil {
		t.Fatalf("Failed to load Hero: %v", err)
	}
	if myHero.LvRow.Lv != 1 {
		t.Fatalf("Expected hero level 1, got: %d", myHero.LvRow.Lv)
	}

	// After creating the hero, update its properties
	myHero.LvRow, err = cms.GetHeroLv(2)
	if err != nil {
		t.Fatalf("Failed to get hero level: %v", err)
	}
	err = updateHero(userId, myHero)
	if err != nil {
		t.Fatalf("Failed to update Hero: %v", err)
	}

	// Verify that the hero was correctly updated
	loadedHero, err := wdb.GetUser(userId)
	if err != nil {
		t.Fatalf("Failed to load Hero: %v", err)
	}
	if loadedHero.LvRow.Lv != 2 {
		t.Fatalf("Expected hero level 2, got: %d", loadedHero.LvRow.Lv)
	}
}

func testTalent(t *testing.T, userId cms.FUserId) {
	talentPresetInfo, err := wdb.GetTalentPresetInfo(userId)

	// Check if the error indicates no rows found
	if err != nil || len(talentPresetInfo.TalentPresets) > 0 {
		t.Fatalf("Expected no talent presets")
	}

	targetPreset := int32(0)
	targetSlot := int32(1)

	talent := &co.FTalent{}
	talent.Level = 1
	talent.Preset = int32(targetPreset)
	talent.Slot = int32(targetSlot)
	talent.No = cms.TalentArr[0].No
	talent.Grade = cms.TalentGradeTypeCrude
	talent.Base = []co.FHeroStat{{
		StatType: cms.HeroStatTypeRegenHpInSec,
		StatVal:  10,
	}, {
		StatType: cms.HeroStatTypeMaxMp,
		StatVal:  100.5,
	}}
	talent.Rand = []co.FHeroStat{{
		StatType: cms.HeroStatTypeRegenHpInSec,
		StatVal:  4.5,
	}, {
		StatType: cms.HeroStatTypeMaxMp,
		StatVal:  200,
	}}

	if err = wdb.UpsertTalent(userId, talent); err != nil {
		t.Fatalf("Failed to save talent")
	}

	talentPresets, err := wdb.GetTalentPresetInfo(userId)
	loadedTalents := talentPresets.TalentPresets
	if err != nil {
		t.Fatalf("Expected to load talents: %v", err)
	}
	if loadedTalents[targetPreset].Talents[targetSlot].Base[0] != talent.Base[0] ||
		loadedTalents[targetPreset].Talents[targetSlot].Base[1] != talent.Base[1] ||
		loadedTalents[targetPreset].Talents[targetSlot].Rand[0] != talent.Rand[0] ||
		loadedTalents[targetPreset].Talents[targetSlot].Rand[1] != talent.Rand[1] {
		t.Fatalf("Talent data mismatch")
	}
}

func testEquip(t *testing.T, userId cms.FUserId) {
	slot := cms.EquipSlotTypeWeaponM

	// Give default equip items
	var equipNos [cms.EquipSlotTypeMax]cms.FEquipNo
	equipNos[slot] = world.MagicDefaultEquip.No
	wdb.CreateEquip(userId, &equipNos)

	// Check change equip operation
	effectNo := cms.FEquipNo(1)
	if err := wdb.SetEquip(userId, int32(slot), effectNo, nil); err != nil {
		t.Fatalf("Failed at saving equip change: %v", err)
	}

	// Reload equip
	var ret [cms.EquipSlotTypeMax]cms.FEquipNo
	err := wdb.GetEquip(userId, &ret)
	if err != nil {
		t.Fatalf("Get equip failed: %v", err)
	}

	if len(ret) != int(cms.EquipSlotTypeMax) {
		t.Fatalf("Loaded equip size (%d) != %d", len(ret), cms.EquipSlotTypeMax)
	}
	validCnt := 0
	for _, elem := range ret {
		if elem != cms.EquipNoInvalid {
			validCnt++
		}
	}
	if validCnt != 1 {
		t.Fatalf("Valid equip slot count (%d) != 1", validCnt)
	}

	if effectNo != ret[slot] {
		t.Fatalf("Loaded equip record mismatched.")
	}
}

func updateHero(userId cms.FUserId, myHero *genv.FUser) error {
	const query string = `
	UPDATE heroes SET lv = ?, dark_lv = ?, paid_installment = ?
	WHERE user_id = ?
	`
	return wdb.GetDbe().ModifySingle(query, myHero.LvRow.Lv, myHero.DarkLv, myHero.PaidInstallment, userId)
}
*/
