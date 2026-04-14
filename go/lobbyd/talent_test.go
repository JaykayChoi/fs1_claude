package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/random"
	"fs1/lobbyd/gconf"
	"reflect"
	"testing"
	"time"
)

func TestHeroDarkLvUp(t *testing.T) {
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

	myHero := k.Store().User
	if myHero.DarkLv != 1 {
		t.Fatal(color.Red("Hero dark level must be 1"))
	}
	if myHero.PaidInstallment != 0 {
		t.Fatal(color.Red("Hero paid installment must be 0"))
	}

	testDarkLvFailure(t, k)
	testDarkLvUpSuccess(t, k, 1)
}

func TestHeroDarkLvUpToMaxLv(t *testing.T) {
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

	curDarkLv := k.Store().User.DarkLv
	for curDarkLv < cms.MaxDarkLevel {
		testDarkLvUpSuccess(t, k, curDarkLv)
		curDarkLv = k.Store().User.DarkLv
	}

	reqCost, _ := kaiju.DarkLvUpCost(cms.MaxDarkLevel)

	k.CheatItem(cms.ItemNoGold, reqCost)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	k.HeroDarkLevelUp()
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("Hero dark level up must fail if the hero has already reached the max level."))
	}
}

func TestTalent(t *testing.T) {
	oldTalentCreateCooltime := gconf.TalentCreateCooltime
	gconf.TalentCreateCooltime = oldTalentCreateCooltime / 10
	defer func() {
		gconf.TalentCreateCooltime = oldTalentCreateCooltime
	}()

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

	myHero := k.Store().User
	if myHero.TalentStatus.TalentCandi != nil {
		t.Fatal(color.Red("Talent candidate must be null"))
	}

	// Create 1st talent
	retCnt := make(map[int32]int)
	preset := testCreateTalent(t, k, 1, cms.TalentConfirmTypeAccept, cms.HeroStanceGirl)
	retCnt[preset]++
	checkTalentCountInPreset(t, k, cms.HeroStanceGirl, retCnt[preset])

	// Create 2nd talent at 1th preset slot
	waitCreationCooltime()
	preset = testCreateTalent(t, k, 1, cms.TalentConfirmTypeAccept, cms.HeroStanceLord)
	retCnt[preset]++
	checkTalentCountInPreset(t, k, cms.HeroStanceLord, retCnt[preset])

	// Create talent but decompose it
	waitCreationCooltime()
	preset = testCreateTalent(t, k, 1, cms.TalentConfirmTypeAccept, cms.HeroStanceGirl)
	retCnt[preset]++
	checkTalentCountInPreset(t, k, cms.HeroStanceGirl, retCnt[preset])

	waitCreationCooltime()
	testCreateTalentCooltime(t, k, oldTalentCreateCooltime)

	waitCreationCooltime()
}

func TestTalentAutoCreation(t *testing.T) {
	oldTalentCreateCooltime := gconf.TalentCreateCooltime
	gconf.TalentCreateCooltime = oldTalentCreateCooltime / 10
	defer func() {
		gconf.TalentCreateCooltime = oldTalentCreateCooltime
	}()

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

	myHero := k.Store().User
	if myHero.TalentStatus.TalentCandi != nil {
		t.Fatal(color.Red("Talent candidate must be null"))
	}

	preset := 1

	setting := kaiju.PickCreateTalentAutoCfg(cms.HeroStanceGirl, preset, myHero.DarkLv)
	k.CreateTalentAutoSet(setting)
	if k.GetLastErr() == nil {
		t.Fatalf(color.Red("Talent create should fail below unlock level: %v"), k.GetLastErr())
	}

	k.ClearRes()

	if err := kaiju.CheatToUnlock(k, cms.TalentAutoUnlockRow); err != nil {
		t.Fatalf(color.Red("Cheat to unlock failed: %v"), err)
	}

	setting = kaiju.PickCreateTalentAutoCfg(cms.HeroStanceGirl, preset, myHero.DarkLv)
	k.CreateTalentAutoSet(setting)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	// Try to create talent without dark energy
	k.CreateTalentAuto()
	if k.GetLastErr() == nil {
		t.Fatalf(color.Red("Talent create should fail with zero dark energy: %v"), k.GetLastErr())
	}

	// Try to create talent with dark enery
	k.CheatItem(cms.ItemNoDarkEnergy, int(setting.Batch))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	k.CreateTalentAuto()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.CreateTalentAuto()
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("Talent auto creation must be failed if there exists unconfirmed creation."))
	}

	stance := cms.HeroStanceGirl

	// Accept created talent
	k.ConfirmTalent(cms.TalentConfirmTypeAccept, stance)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Talent confirm failed: %v"), k.GetLastErr())
	}

	time.Sleep(gconf.TalentCreateCooltime)

	k.CheatItem(cms.ItemNoDarkEnergy, int(setting.Batch))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	k.CreateTalentAuto()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Talent auto creation failed: %v"), k.GetLastErr())
	}

	// cancel test
	k.ConfirmTalent(cms.TalentConfirmTypeCancel, stance)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Talent confirm failed: %v"), k.GetLastErr())
	}

	k.ConfirmTalent(cms.TalentConfirmTypeAccept, stance)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("Talent confirm must be failed after cancel"))
	}
}

func TestTalentAutoCfgSet(t *testing.T) {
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

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	myHero := k.Store().User
	preset := 1
	stance := cms.HeroStanceLord

	setting := kaiju.PickCreateTalentAutoCfg(cms.HeroStanceGirl, preset, myHero.DarkLv)
	k.CreateTalentAutoSet(setting)
	if k.GetLastErr() == nil {
		t.Fatalf(color.Red("Talent create should fail below unlock level: %v"), k.GetLastErr())
	}

	// Check batch count
	row := cms.TalentCreateRatioPack[cms.FTalentCreateRatioPackNo(myHero.DarkLv)]
	setting.Batch = 0
	k.CreateTalentAutoSet(setting)
	if k.GetLastErr() == nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	setting.Batch = row.AutoCreateCount + 1
	k.CreateTalentAutoSet(setting)
	if k.GetLastErr() == nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	// Check grade
	allowedGrade, _ := cms.MaxAllowedTalentGradeRange[int32(myHero.DarkLv)]
	setting.Batch = 1
	setting.Grade = allowedGrade.GradeMin - 1
	if k.GetLastErr() == nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	setting.Grade = allowedGrade.GradeMax + 1
	if k.GetLastErr() == nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ClearRes()

	if err := kaiju.CheatToUnlock(k, cms.TalentAutoUnlockRow); err != nil {
		t.Fatalf(color.Red("Cheat to unlock failed: %v"), err)
	}

	setting = kaiju.PickCreateTalentAutoCfg(stance, preset, myHero.DarkLv)
	setting.Property.Cond2 = append(setting.Property.Cond2, cms.HeroStatTypeAccuracy, cms.HeroStatTypeAccuracyRatio)
	k.CreateTalentAutoSet(setting)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	if myHero.TalentStatus.PresetInfo.AutoCfgs.Grade != setting.Grade {
		t.Fatal(color.Red("Grade mismatch"))
	}

	if myHero.TalentStatus.PresetInfo.AutoCfgs.Batch != setting.Batch {
		t.Fatal(color.Red("Batch cnt mismatch"))
	}

	if myHero.TalentStatus.PresetInfo.AutoCfgs.Cfgs[int32(preset)].Cond2[0] !=
		setting.Property.Cond2[0] {
		t.Fatal(color.Red("Cond mismatch"))
	}
	if myHero.TalentStatus.PresetInfo.AutoCfgs.Cfgs[int32(preset)].Cond2[1] !=
		setting.Property.Cond2[1] {
		t.Fatal(color.Red("Cond mismatch"))
	}
}

// talent 생성 후 confirm을 하지 않고 재 로그인시 동일한 속성의 talent가 생성되는지 테스트
func TestTalentCandidate(t *testing.T) {
	oldTalentCreateCooltime := gconf.TalentCreateCooltime
	gconf.TalentCreateCooltime = oldTalentCreateCooltime / 10
	defer func() {
		gconf.TalentCreateCooltime = oldTalentCreateCooltime
	}()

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

	if k.Store().User.TalentStatus.TalentCandi != nil {
		t.Fatal(color.Red("Talent candidate must be null"))
	}

	// Try to create talent with dark enery
	k.CheatItem(cms.ItemNoDarkEnergy, 2)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	k.CreateTalent()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Talent create failed: %v"), k.GetLastErr())
	}

	beforeCand := *(k.Store().User.TalentStatus.TalentCandi)

	k.Logout()

	k2 := kaiju.New(config)
	k2.DevLogin(k.DevAccount(), k.DevPassword())
	k2.ReqStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k2.CreateTalent()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Talent create failed: %v"), k.GetLastErr())
	}

	afterCand := *(k2.Store().User.TalentStatus.TalentCandi)

	if !reflect.DeepEqual(beforeCand, afterCand) {
		t.Fatal(color.Red("Talent random number generator mangement error"))
	}
}

func TestTalentPresetName(t *testing.T) {
	oldTalentCreateCooltime := gconf.TalentCreateCooltime
	gconf.TalentCreateCooltime = oldTalentCreateCooltime / 10
	defer func() {
		gconf.TalentCreateCooltime = oldTalentCreateCooltime
	}()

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

	myHero := k.Store().User
	if myHero.TalentStatus.TalentCandi != nil {
		t.Fatal(color.Red("Talent candidate must be null"))
	}

	// Create 1st talent
	testCreateTalent(t, k, 1, cms.TalentConfirmTypeAccept, cms.HeroStanceGirl)

	preset := int32(0)
	presetName := "blabla"
	k.SetTalentPresetName(preset, presetName)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	retName := myHero.TalentStatus.PresetInfo.TalentPresets[0].Name
	if retName != presetName {
		t.Fatalf(color.Red("Preset name mismatch. %s != %s"), retName, presetName)
	}
	k.UnsetTalentPresetName(preset)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	retName = myHero.TalentStatus.PresetInfo.TalentPresets[0].Name
	if retName != "" {
		t.Fatal(color.Red("Preset name does not cleard."))
	}

	k.SetTalentPresetName(preset, presetName)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.SetTalentPresetName(preset, "")
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("Setting empty preset name must be failed"))
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	myHero = k2.Store().User
	retName = myHero.TalentStatus.PresetInfo.TalentPresets[0].Name
	if retName != presetName {
		t.Fatalf(color.Red("Preset name mismatch. %s != %s"), retName, presetName)
	}
}

func testDarkLvFailure(t *testing.T, k *kaiju.FKaiju) {
	k.HeroDarkLevelUp()
	if k.GetLastErr() == nil {
		t.Fatalf(color.Red("Hero dark level up must be fail with no gold: %v"), k.GetLastErr())
	}
}

func testDarkLvUpSuccess(t *testing.T, k *kaiju.FKaiju, darkLv int) {
	reqCost, reqPaidInstallment := kaiju.DarkLvUpCost(darkLv)

	prevPaidInstallment := k.Store().User.PaidInstallment
	prevDarkLv := k.Store().User.DarkLv

	for i := prevPaidInstallment; i < reqPaidInstallment; i++ {
		k.CheatItem(cms.ItemNoGold, reqCost)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
		}

		k.HeroDarkLevelUp()
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Hero dark level up failed: %v"), k.GetLastErr())
		}
	}

	if k.Store().User.DarkLv != prevDarkLv+1 {
		t.Fatal(color.Red("DarkLv up failed"))
	}
}

func testCreateTalent(t *testing.T, k *kaiju.FKaiju, prepareCostAmount int,
	accept cms.ETalentConfirmType, stance cms.EHeroStance) int32 {
	// Try to create talent without dark energy.
	k.CreateTalent()
	if k.GetLastErr() == nil {
		// toast error이므로 접속이 유지됨
		t.Fatalf(color.Red("Talent create should fail with zero dark energy: %v"), k.GetLastErr())
	}

	// Try to create talent with dark enery
	k.CheatItem(cms.ItemNoDarkEnergy, prepareCostAmount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	countBefore := k.CountItem(cms.ItemNoDarkEnergy)

	myHero := k.GetUser()
	preset := myHero.GetCurrentTalentPreset(stance)
	talentPreset := myHero.TalentStatus.PresetInfo.TalentPresets[preset]

	k.CreateTalent()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Talent create failed: %v"), k.GetLastErr())
	}

	found := false
	maxTryCnt := 10
	for i := 0; i < maxTryCnt; i++ {
		if talentPreset.Talents[myHero.TalentStatus.TalentCandi.Slot] != nil {
			// Decompose created talent
			k.ConfirmTalent(cms.TalentConfirmTypeReject, stance)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("Talent confirm failed: %v"), k.GetLastErr())
			}
			waitCreationCooltime()
			k.CheatItem(cms.ItemNoDarkEnergy, prepareCostAmount)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
			}
			k.CreateTalent()
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("Talent create failed: %v"), k.GetLastErr())
			}
		} else {
			found = true
			break
		}
	}
	if !found {
		t.Fatalf(color.Red("Created talent with same preset and slot %d times"), maxTryCnt)
	}

	// Accept created talent
	k.ConfirmTalent(accept, stance)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Talent confirm failed: %v"), k.GetLastErr())
	}

	countAfter := k.CountItem(cms.ItemNoDarkEnergy)
	coutnExpected := countBefore - 1
	if countAfter != coutnExpected {
		t.Fatalf(color.Red("There should be %d dark energy, but left %d"), coutnExpected, countAfter)
	}

	return preset
}

func testCreateTalentCooltime(t *testing.T, k *kaiju.FKaiju, orgCooltime time.Duration) {
	// Try to create talent with dark enery
	k.CheatItem(cms.ItemNoDarkEnergy, 2)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	k.CreateTalent()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Talent create failed: %v"), k.GetLastErr())
	}

	stance := cms.HeroStanceGirl

	// Accept created talent
	k.ConfirmTalent(cms.TalentConfirmTypeAccept, stance)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Talent confirm failed: %v"), k.GetLastErr())
	}

	oldCooltime := gconf.TalentCreateCooltime
	gconf.TalentCreateCooltime = orgCooltime
	k.CreateTalent()
	gconf.TalentCreateCooltime = oldCooltime

	if k.GetLastErr() == nil {
		t.Fatal(color.Red("Talent create must be failed with cooltime error"))
	}

	waitCreationCooltime()

	k.CreateTalent()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Talent create failed: %v"), k.GetLastErr())
	}

	// Accept created talent
	k.ConfirmTalent(cms.TalentConfirmTypeAccept, stance)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Talent confirm failed: %v"), k.GetLastErr())
	}
}

func checkTalentCountInPreset(t *testing.T, k *kaiju.FKaiju, stance cms.EHeroStance, targetCnt int) {
	k.Logout()
	k.DevLogin(k.DevAccount(), k.DevPassword())
	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	preset := k.GetUser().GetCurrentTalentPreset(stance)
	talentPreset := k.Store().User.TalentStatus.PresetInfo.TalentPresets[preset]
	curTalentLen := len(talentPreset.Talents)

	if curTalentLen != targetCnt {
		t.Fatalf(color.Red("The talent count mismatch of %dth preset: %d != %d"),
			preset, curTalentLen, targetCnt)
	}
}

func waitCreationCooltime() {
	time.Sleep(gconf.TalentCreateCooltime)
}
*/
