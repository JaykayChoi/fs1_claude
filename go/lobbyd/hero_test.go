package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/random"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"slices"
	"testing"
	"time"
)

func TestEnchantWeaponMastery(t *testing.T) {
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

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.WeaponMasteryUnlockRow) })

	myHero := k.Store().User
	if myHero.WeaponMastery == nil {
		t.Fatal(color.Red("Weapon mastery is nil"))
	}

	for masteryType := range cms.WeaponMasteryTypeMax {
		maxSlot := cms.GetWeaponMasteryMaxSlots(masteryType)
		testSlot := random.RangeInc(1, int(maxSlot))

		masteryRow := cms.GetWeaponMastery(masteryType, int32(testSlot))
		k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, masteryRow.UnlockNoRow) })

		t.Run(fmt.Sprintf("LvUp-%v-slot-%d", masteryType, testSlot), func(t *testing.T) {
			testEnchantWeaponMasterySuccess(t, k, masteryType, int32(testSlot))
		})
	}
}

func TestEnchantWeaponMasteryByOneShot(t *testing.T) {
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

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.WeaponMasteryUnlockRow) })

	myHero := k.Store().User
	if myHero.WeaponMastery == nil {
		t.Fatal(color.Red("Weapon mastery is nil"))
	}

	for masteryType := range cms.WeaponMasteryTypeMax {
		maxSlot := cms.GetWeaponMasteryMaxSlots(masteryType)
		testSlot := random.RangeInc(1, int(maxSlot))

		masteryRow := cms.GetWeaponMastery(masteryType, int32(testSlot))
		k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, masteryRow.UnlockNoRow) })

		t.Run(fmt.Sprintf("LvUp-%v-slot-%d", masteryType, testSlot), func(t *testing.T) {
			testEnchantWeaponMasterySuccessByOneShot(t, k, masteryType, int32(testSlot))
		})
	}
}

func TestResetWeaponMastery(t *testing.T) {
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

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.WeaponMasteryUnlockRow) })

	myHero := k.Store().User
	if myHero.WeaponMastery == nil {
		t.Fatal(color.Red("Weapon mastery is nil"))
	}

	// 치트키를 사용하여 아이템 지급하고 전문화 수행
	// 소비된 아이템 수량을 기록해 둔다
	testSlot := int32(1)
	for masteryType := range cms.WeaponMasteryTypeMax {
		masteryRow := cms.GetWeaponMastery(masteryType, int32(testSlot))
		k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, masteryRow.UnlockNoRow) })

		cost := 0
		// 무기 전문화
		maxStep := masteryRow.EnchantPackNoRow.MaxStep
		for i := int32(0); i < maxStep; i++ {
			maxLv := masteryRow.EnchantPackNoRow.MaxLvs[i]
			// 유저의 마스터리 스텝이 max가 아닐 때는 maxLv 까지 계산한다.
			for j := int32(1); j <= maxLv; j++ {
				enchantRow := cms.GetWeaponMasteryEnchant(masteryRow, i, j)

				k.CheatItem(enchantRow.ReqItemNo, int(enchantRow.ReqItemAmount))
				if k.GetLastErr() != nil {
					t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
				}
				itemAmount := enchantRow.ReqItemAmount
				k.EnchantWeaponMastery(masteryType, testSlot, itemAmount)
				if k.GetLastErr() != nil {
					t.Fatalf(color.Red("weapon mastery level up failed: %v"), k.GetLastErr())
				}
				cost += int(itemAmount)
			}
		}
		// 현재 스텝에서는 현재레벨의 전레벨까지 계산한다.
		{
			maxLv := masteryRow.EnchantPackNoRow.MaxLvs[maxStep]
			for j := int32(1); j < maxLv; j++ {
				enchantRow := cms.GetWeaponMasteryEnchant(masteryRow, maxStep, j)

				k.CheatItem(enchantRow.ReqItemNo, int(enchantRow.ReqItemAmount))
				if k.GetLastErr() != nil {
					t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
				}
				itemAmount := enchantRow.ReqItemAmount
				k.EnchantWeaponMastery(masteryType, testSlot, itemAmount)
				if k.GetLastErr() != nil {
					t.Fatalf(color.Red("weapon mastery level up failed: %v"), k.GetLastErr())
				}
				cost += int(itemAmount)
			}
		}

		// 무기 전문화 리셋
		k.ResetWeaponMastery(masteryType)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
		}

		// 보상 아이템의 수량이 전문화 때 소바한 수량과 같은지 검사
		refundCnt := k.CountItem(cms.GetWeaponMasteryRefundItem(masteryType).No)
		if cost != refundCnt {
			t.Fatalf(color.Red("weapon mastery reset item cnt mismatch: %d != %d"), cost, refundCnt)
		}
	}

	for masteryType := range cms.WeaponMasteryTypeMax {
		masteryRow := cms.GetWeaponMastery(masteryType, int32(testSlot))
		enchantRow := cms.GetWeaponMasteryEnchant(masteryRow, 0, 1)
		refundItemNo := cms.GetWeaponMasteryRefundItem(masteryType).No

		k.CheatItem(enchantRow.ReqItemNo, 1)

		beforeCnt := k.CountItem(enchantRow.ReqItemNo)
		refundCnt := k.CountItem(refundItemNo)
		// 회수한 아이템의 갯수가 충분하므로 최대 스텝의 최대 레벨까지 한번에 인첸트 되야 함
		k.EnchantWeaponMastery(masteryType, testSlot, int32(refundCnt))
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("weapon mastery level up failed: %v"), k.GetLastErr())
		}
		afterCnt := k.CountItem(enchantRow.ReqItemNo)
		// 오리지널 아이템은 패킷에 수량이 주어져도 소모되지 않아야 함
		if beforeCnt != afterCnt {
			t.Fatalf(color.Red("original item cnt mismatch: %d != %d"), beforeCnt, afterCnt)
		}
		refundCnt = k.CountItem(refundItemNo)
		if refundCnt != 0 {
			t.Fatalf(color.Red("weapon mastery reset item cnt mismatch: %d != 0"), refundCnt)
		}
	}
}

func TestEmptyResetWeaponMastery(t *testing.T) {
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

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.WeaponMasteryUnlockRow) })

	myHero := k.Store().User
	if myHero.WeaponMastery == nil {
		t.Fatal(color.Red("Weapon mastery is nil"))
	}

	// 무기 전문화 리셋
	for masteryType := range cms.WeaponMasteryTypeMax {
		k.ResetWeaponMastery(masteryType)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
		}
	}
}

// go test . -v -run ^TestMasekiAlchemyCreate -long
func TestMasekiAlchemyCreate(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	const createDurationSec = 2

	oldDuration := cms.TaliaMasekiAlchemyPackRow.MasekiCreateDuration
	cms.TaliaMasekiAlchemyPackRow.MasekiCreateDuration = createDurationSec
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
		cms.TaliaMasekiAlchemyPackRow.MasekiCreateDuration = oldDuration
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	myMa := k.Store().User.MasekiAlchemy
	if !myMa.CreateFinishTime.IsZero() {
		t.Fatal(color.Red("Maseki alchemy create is already in progress"))
	}

	t.Logf("%v start create", nowString())

	kaiju.CheatToUnlock(k, cms.TaliaMasekiAlchemyPackRow.UnlockNoRow)
	k.HeroMasekiAlchemyStartCreate()
	myMa = k.Store().User.MasekiAlchemy
	if myMa.CreateFinishTime.IsZero() {
		t.Fatalf(color.Red("Maseki alchemy create is not in progress: %v"), k.GetLastErr())
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatal(color.Red("%v"), err)
	}

	myMa = k2.Store().User.MasekiAlchemy
	if myMa.CreateFinishTime.IsZero() {
		t.Fatal(color.Red("Maseki alchemy create is not in progress after login"))
	}

	time.Sleep(createDurationSec * time.Second)

	k2.HeroMasekiAlchemyFinishCreate()
	myMa = k2.Store().User.MasekiAlchemy
	if !myMa.CreateFinishTime.IsZero() {
		t.Fatalf(color.Red("Maseki alchemy create is not finished: %v"), k2.GetLastErr())
	}

	k3, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatal(color.Red("%v"), err)
	}

	item := kaiju.PickFirstOwnedMasekiItem(k3)
	if item == nil {
		t.Fatal(color.Red("Maseki item is not created"))
	}

	t.Logf("%v maseki item is created: %v %s", nowString(),
		item.GetRow().ItemGrade, item.GetRow().Name)

	t.Logf("%v start create again", nowString())

	k3.HeroMasekiAlchemyStartCreate()
	time.Sleep(createDurationSec * time.Second)
	k3.ContinueOnNoError(func() { k3.HeroMasekiAlchemyFinishCreate() })
	lp, ok := k3.LastL2cPacket().(*l2c.FHeroMasekiAlchemyFinishCreate)
	if !ok {
		t.Fatalf(color.Red("Last packet is not expected: %v"), k3.GetLastErr())
	}
	if len(lp.ItemStatus) == 0 {
		t.Fatal(color.Red("Maseki item is not created"))
	}

	k3.HeroMasekiAlchemyStartCreate()
	k3.ContinueOnNoError(func() { k3.CheatMaFinishCreate() })
	lp2, ok := k3.LastL2cPacket().(*l2c.FCheatMaFinishCreate)
	if !ok {
		t.Fatalf(color.Red("Last packet is not expected: %v"), k3.GetLastErr())
	}
	if len(lp2.ItemStatus) == 0 {
		t.Fatal(color.Red("Maseki item is not created"))
	}

	k3.HeroMasekiAlchemyStartCreate()
	k3.ContinueOnNoError(func() { k3.CheatMaCompleteCreate() })
	k3.ContinueOnNoError(func() { k3.HeroMasekiAlchemyFinishCreate() })
	lp, ok = k3.LastL2cPacket().(*l2c.FHeroMasekiAlchemyFinishCreate)
	if !ok {
		t.Fatalf(color.Red("Last packet is not expected: %v"), k3.GetLastErr())
	}
	if len(lp.ItemStatus) == 0 {
		t.Fatal(color.Red("Maseki item is not created"))
	}
}

// go test . -v -run ^TestMasekiAlchemyEnchant -long
func TestMasekiAlchemyEnchant(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	const createDurationSec = 3

	oldDuration := cms.TaliaMasekiAlchemyPackRow.MasekiCreateDuration
	cms.TaliaMasekiAlchemyPackRow.MasekiCreateDuration = createDurationSec
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
		cms.TaliaMasekiAlchemyPackRow.MasekiCreateDuration = oldDuration
	}()

	kj, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(kj)
	}

	kaiju.CheatToUnlock(kj, cms.TaliaMasekiAlchemyPackRow.UnlockNoRow)

ALL_STEP_UP:
	for i, grade := range cms.MaEnchantRows {
		for j, lv := range grade {
			for k, step := range lv {
				myMa := kj.Store().User.MasekiAlchemy
				t.Logf("%v Current step: %d %d %d", nowString(), myMa.Grade, myMa.Lv, myMa.Step)

				if myMa.Grade != i+1 {
					t.Fatalf(color.Red("Maseki alchemy grade mismatch: %d %d"), myMa.Grade, i+1)
				}
				if myMa.Lv != j+1 {
					t.Fatalf(color.Red("Maseki alchemy level mismatch: %d %d"), myMa.Lv, j+1)
				}
				if myMa.Step != k+1 {
					t.Fatalf(color.Red("Maseki alchemy step mismatch: %d %d"), myMa.Step, k+1)
				}
				if !myMa.CanEnchant() {
					t.Logf("%v Enchanted to max", nowString())
					break ALL_STEP_UP
				}
				kj.CheatItem(step.ItemNo, int(step.Amount))
				kj.ContinueOnNoError(func() { kj.HeroMasekiAlchemyEnchant() })
				if kj.GetLastErr() != nil {
					t.Fatalf(color.Red("Maseki alchemy step up failed: %v"), kj.GetLastErr())
				}
			}
		}
	}

	durationRatio := kaiju.GatherMaContentStat(kj, cms.ContentStatTypeTaliaCreateDurationRatio)
	gain := kaiju.GatherMaContentStat(kj, cms.ContentStatTypeTaliaCreateGain)

	duration := world.GetMaCreateDuration(durationRatio)
	tryCount := world.GetMaCreateCount(gain)
	t.Logf("%v Maseki alchemy create duration: %v count: %d", nowString(), duration, tryCount)

	kj.HeroMasekiAlchemyStartCreate()
	time.Sleep(duration)
	kj.ContinueOnNoError(func() { kj.HeroMasekiAlchemyFinishCreate() })
	if err := kj.GetLastErr(); err != nil {
		t.Fatalf(color.Red("Maseki alchemy create failed: %v"), err)
	}

	lp := kj.LastL2cPacket().(*l2c.FHeroMasekiAlchemyFinishCreate)
	t.Logf("%v Maseki item created: %d", nowString(), len(lp.ItemStatus))
}

func TestLumi(t *testing.T) {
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

	myLumi := k.Store().User.Lumi
	if myLumi.Exp != 0 {
		t.Fatal(color.Red("Lumi exp is not zero"))
	}

	t.Run("lumi-gazua-1", func(t *testing.T) {
		testLumiGazua(t, k)
	})
	t.Run("lumi-gazua-2", func(t *testing.T) {
		testLumiGazua(t, k)
	})

	gachaRow := cms.GetLumiLvByExp(int(myLumi.Exp))
	for i := range gachaRow.NumOpenSlots {
		k.HeroLumiChangeLock(0, i, true)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Lumi lock failed: %v"), k.GetLastErr())
		}
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	myLumi = k2.Store().User.Lumi
	gachaRow = cms.GetLumiLvByExp(int(myLumi.Exp))
	slots := myLumi.Presets[0].Slots
	if len(slots) != int(gachaRow.NumOpenSlots) {
		t.Fatalf(color.Red("Lumi slots are not set: %d"), len(myLumi.Presets[0].Slots))
	}
	for i := range slots {
		if !slots[i].Locked {
			t.Fatalf(color.Red("Lumi slot %d is not locked"), i)
		}
	}

	numLockedSlots := int(gachaRow.NumOpenSlots - 1)
	costAmount := cms.GetLumiEnchantCostAmount(numLockedSlots)
	for i := range gachaRow.NumOpenSlots {
		oldSlots := slices.Clone(myLumi.Presets[0].Slots)
		k2.HeroLumiChangeLock(0, i, false)
		k2.ContinueOnNoError(func() {
			k2.CheatItem(cms.LumiStatGachaPackRow.EnchantItemNo, costAmount)
		})
		k2.ContinueOnNoError(func() { k2.HeroLumiGazua(0, 1) })
		k2.ContinueOnNoError(func() { k2.HeroLumiChangeLock(0, i, true) })
		if k2.GetLastErr() != nil {
			t.Fatalf(color.Red("Lumi lock/unlock failed: %v"), k2.GetLastErr())
		}
		slots := myLumi.Presets[0].Slots
		for j := range gachaRow.NumOpenSlots {
			if i == j {
				// unlocked slot
				if slots[j].Stat == oldSlots[j].Stat {
					t.Logf(color.Red("Lumi stat value is not changed %v %v"), slots[j].Stat, oldSlots[j].Stat)
				}
			} else {
				// locked slot
				if slots[j].Stat != oldSlots[j].Stat {
					t.Fatal(color.Red("Lumi stat value is changed"))
				}
			}
		}
	}
}

func TestLumiReward(t *testing.T) {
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

	kaiju.CheatToUnlock(k, cms.LumiStatGachaPackRow.UnlockNoRow)
	k.CheatLumiSetExp(cms.GetMaxLumiLv().ExpAcc)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Lumi set exp failed: %v"), k.GetLastErr())
	}

	myLumi := k.Store().User.Lumi
	myLv := int(cms.GetLumiLvByExp(int(myLumi.Exp)).Lv)
	rewardedItems := make(map[cms.FItemNo]*gconf.FItem)

	for i := range myLv - 1 {
		k.HeroLumiGetLvReward()
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Lumi get level reward failed: %v"), k.GetLastErr())
		}
		gachaRow := cms.LumiStatGachaPackRow.StatGachaNoRows[i]
		witem.AddAmountToConfMap(gachaRow.RewardItemNoRow, int(gachaRow.RewardItemAmount),
			rewardedItems)
	}

	for _, item := range rewardedItems {
		if k.CountItem(item.Row.No) < item.Amount {
			t.Fatalf(color.Red("Lumi reward item is not added: %d %d"), item.Row.No, item.Amount)
		}
	}
}

// go test . -v -run ^TestLumiLevels -long
func TestLumiLevels(t *testing.T) {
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

	kaiju.CheatToUnlock(k, cms.LumiStatGachaPackRow.UnlockNoRow)

	myLumi := k.Store().User.Lumi
	const maxLog = 5
	logCounter := maxLog

	for i := 0; i < 10000; i++ {
		oldGachaRow := cms.GetLumiLvByExp(int(myLumi.Exp))

		t.Run(fmt.Sprintf("lumi-gazua-%d", i+1), func(t *testing.T) {
			testLumiGazua(t, k)
		})

		gachaRow := cms.GetLumiLvByExp(int(myLumi.Exp))
		slots := myLumi.Presets[0].Slots

		if gVeryVerbose || logCounter > 0 {
			t.Logf("%s lv %d exp %d slots %d %v", nowString(), gachaRow.Lv, myLumi.Exp, len(slots), slots)
		}

		if oldGachaRow.Lv != gachaRow.Lv {
			logCounter = maxLog
		} else {
			logCounter--
		}
	}
}

// go test . -v -run ^TestCollection -long
func TestCollection(t *testing.T) {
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

	testRow := cms.CollectionArr[0]

	for _, row := range cms.CollectionArr {
		if row.CollectionType == cms.CollectionTypeRelic {
			testRow = row
			break
		}
	}

	k.CheatItem(testRow.EnchantMaterialItemNo[0], int(testRow.EnchantMaterialAmount[0]))
	k.ContinueOnNoError(func() { k.HeroCollectionUnlock(testRow.No) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Collection unlock failed: %v"), k.GetLastErr())
	}

	entry, ok := k.Store().User.Collection.Entries[testRow.No]
	if !ok {
		t.Fatal(color.Red("Collection entry is nil"))
	}
	if entry.Star != 1 || entry.Lv != 1 {
		t.Fatalf(color.Red("Collection entry star/lv mismatch: %d/%d"), entry.Star, entry.Lv)
	}

	maxStar := int32(len(testRow.EnchantMaterialItemNo))
	for i := int32(1); i < maxStar; i++ {
		if testRow.ConversionNoRow != nil && i >= testRow.ConversionNoRow.ReqStar &&
			testRow.ConversionNoRow.OutItemNo == testRow.EnchantMaterialItemNo[i] {
			t.Logf("%v cheating %s instead of %s", nowString(),
				testRow.ConversionNoRow.InItemNoRow.Name, testRow.ConversionNoRow.OutItemNoRow.Name)
			k.CheatItem(testRow.ConversionNoRow.InItemNo, int(testRow.EnchantMaterialAmount[i]))
		} else {
			k.CheatItem(testRow.EnchantMaterialItemNo[i], int(testRow.EnchantMaterialAmount[i]+1))
		}
		k.ContinueOnNoError(func() { k.HeroCollectionEnchantStar(testRow.No) })
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Collection enchant failed: %v"), k.GetLastErr())
		}

		entry := k.Store().User.Collection.Entries[testRow.No]
		if entry.Star != i+1 || entry.Lv != 1 {
			t.Fatalf(color.Red("Collection entry star mismatch: %d"), entry.Star)
		}
	}

	maxLv := cms.GetCollectionMaxLv()
	for i := int32(1); i < maxLv; i++ {
		k.CheatItem(cms.CollectionLvArr[i-1].MaterialItemNo,
			int(cms.CollectionLvArr[i-1].MaterialAmount))
		k.ContinueOnNoError(func() { k.HeroCollectionEnchantLv(testRow.No) })
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Collection enchant failed: %v"), k.GetLastErr())
		}

		entry := k.Store().User.Collection.Entries[testRow.No]
		if entry.Lv != i+1 || entry.Star != maxStar {
			t.Fatalf(color.Red("Collection entry lv mismatch: %d"), entry.Lv)
		}
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatal(color.Red("%v"), err)
	}

	entry, ok = k2.Store().User.Collection.Entries[testRow.No]
	if !ok {
		t.Fatal(color.Red("Collection entry is nil"))
	}
	if entry.Star != maxStar || entry.Lv != maxLv {
		t.Fatalf(color.Red("Collection entry star/lv mismatch: %d/%d"), entry.Star, entry.Lv)
	}
}

func testEnchantWeaponMasterySuccess(t *testing.T, k *kaiju.FKaiju, masteryType cms.EWeaponMasteryType, masterySlot int32) {
	weaponMasterySlot := k.Store().User.WeaponMastery[masteryType][masterySlot]
	masteryRow := cms.GetWeaponMastery(masteryType, masterySlot)
	enchantPackRow := cms.GetWeaponMastery(masteryType, masterySlot).EnchantPackNoRow
	maxStep := enchantPackRow.MaxStep
	maxLv := enchantPackRow.MaxLvs[weaponMasterySlot.Step]

	for i := 0; i < int(maxStep); i++ {
		for j := 1; j <= int(maxLv); j++ {
			enchantRow := cms.GetWeaponMasteryEnchant(masteryRow, weaponMasterySlot.Step, weaponMasterySlot.Lv)
			prevStep := weaponMasterySlot.Step
			prevLv := weaponMasterySlot.Lv

			k.CheatItem(enchantRow.ReqItemNo, int(enchantRow.ReqItemAmount))
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
			}

			itemAmount := int32(enchantRow.ReqItemAmount / 2)

			if itemAmount < enchantRow.ReqItemAmount {
				// first try with half amount of item
				prevPaidInstallment := weaponMasterySlot.PaidInstallment
				k.EnchantWeaponMastery(masteryType, masterySlot, itemAmount)
				if k.GetLastErr() != nil {
					t.Fatalf(color.Red("enchanting weapon mastery failed: %v"), k.GetLastErr())
				}

				checkWeaponMasterySlotOfDB(t, k.UserId(), masteryType, masterySlot, k.Store().User.WeaponMastery[masteryType][masterySlot])

				if weaponMasterySlot.Step != prevStep {
					t.Fatal(color.Red("step must not be changed."))
				}
				if weaponMasterySlot.Lv != prevLv {
					t.Fatal(color.Red("weapon mastery level must not be changed."))
				}
				if weaponMasterySlot.PaidInstallment != (prevPaidInstallment + itemAmount) {
					t.Fatal(color.Red("paid installment mismatched."))
				}
				itemAmount = enchantRow.ReqItemAmount - itemAmount
			}

			// final try with remaining amount of item
			k.EnchantWeaponMastery(masteryType, masterySlot, itemAmount)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("weapon mastery level up failed: %v"), k.GetLastErr())
			}

			checkWeaponMasterySlotOfDB(t, k.UserId(), masteryType, masterySlot, k.Store().User.WeaponMastery[masteryType][masterySlot])

			if j == int(maxLv) {
				if weaponMasterySlot.Step != prevStep+1 {
					t.Fatalf(color.Red("step must be increased. prevStep(%d), curStep(%d)"), prevStep, weaponMasterySlot.Step)
				}
				if weaponMasterySlot.Lv != 1 {
					t.Fatal(color.Red("weapon mastery level must be 1."))
				}
			} else {
				if weaponMasterySlot.Step != prevStep {
					t.Fatal(color.Red("step must not be changed."))
				}
				if weaponMasterySlot.Lv != prevLv+1 {
					t.Fatalf(color.Red("weapon mastery level must be increased. prevLv(%d), curLv(%d)"), prevLv, weaponMasterySlot.Lv)
				}
			}
			if weaponMasterySlot.PaidInstallment != int32(0) {
				t.Fatal(color.Red("paid installment must be zero."))
			}
		}
	}
}

func testEnchantWeaponMasterySuccessByOneShot(t *testing.T, k *kaiju.FKaiju, masteryType cms.EWeaponMasteryType, masterySlot int32) {
	weaponMasterySlot := k.Store().User.WeaponMastery[masteryType][masterySlot]
	masteryRow := cms.GetWeaponMastery(masteryType, masterySlot)
	enchantPackRow := cms.GetWeaponMastery(masteryType, masterySlot).EnchantPackNoRow

	maxStep := enchantPackRow.MaxStep
	maxLv := enchantPackRow.MaxLvs[maxStep]

	costItemNo := cms.GetWeaponMasteryEnchant(masteryRow, 0, 1).ReqItemNo
	costAmount := int32(2100000000)

	k.CheatItem(costItemNo, int(costAmount))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	k.EnchantWeaponMastery(masteryType, masterySlot, costAmount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("enchanting weapon mastery failed: %v"), k.GetLastErr())
	}

	checkWeaponMasterySlotOfDB(t, k.UserId(), masteryType, masterySlot, k.Store().User.WeaponMastery[masteryType][masterySlot])

	if weaponMasterySlot.Step != maxStep {
		t.Fatal(color.Red("weapon mastery must be reached at max step: %d != %d"), weaponMasterySlot.Step, maxStep)
	}

	if weaponMasterySlot.Lv != maxLv {
		t.Fatal(color.Red("weapon mastery must be reached at max level: %d != %d"), weaponMasterySlot.Lv, maxLv)
	}
	if weaponMasterySlot.PaidInstallment != 0 {
		t.Fatal(color.Red("paid installment must be 0: %d"), weaponMasterySlot.PaidInstallment)
	}
}

func checkWeaponMasterySlotOfDB(t *testing.T, userId cms.FUserId,
	masteryType cms.EWeaponMasteryType, masterySlot int32, weaponMasterySlot *co.FWeaponMasterySlot) {
	weaponMastery, err := wdb.GetWeaponMastery(userId)
	if err != nil {
		t.Fatalf(color.Red("weapon mastery level up db operation failed: %v"), err)
	}
	dbVal := weaponMastery[masteryType][masterySlot]
	if dbVal.Step != weaponMasterySlot.Step {
		t.Fatal(color.Red("weapon mastery step mismatch"))
	}
	if dbVal.Lv != weaponMasterySlot.Lv {
		t.Fatal(color.Red("weapon mastery level mismatch"))
	}
	if dbVal.PaidInstallment != weaponMasterySlot.PaidInstallment {
		t.Fatal(color.Red("weapon mastery paid installment mismatch"))
	}
}

func testLumiGazua(t *testing.T, k *kaiju.FKaiju) {
	myLumi := k.Store().User.Lumi
	oldExp := myLumi.Exp
	oldSlots := myLumi.Presets[0].Slots
	gachaRow := cms.GetLumiLvByExp(int(oldExp))

	kaiju.CheatToUnlock(k, cms.LumiStatGachaPackRow.UnlockNoRow)
	k.CheatItem(cms.LumiStatGachaPackRow.EnchantItemNo, cms.GetLumiEnchantCostAmount(0))
	k.ContinueOnNoError(func() { k.HeroLumiGazua(0, gachaRow.NumOpenSlots) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Lumi gacha failed: %v"), k.GetLastErr())
	}

	if myLumi.Exp <= oldExp {
		t.Fatal(color.Red("Lumi exp is not increased"))
	}

	slots := myLumi.Presets[0].Slots
	if len(slots) != int(gachaRow.NumOpenSlots) {
		t.Fatalf(color.Red("Lumi slots are not set: %d"), len(myLumi.Presets[0].Slots))
	}
	if slices.Equal(oldSlots, slots) {
		t.Fatal(color.Red("Lumi slot is not changed"))
	}
}
*/
