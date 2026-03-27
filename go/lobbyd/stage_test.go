package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*

import (
	"fmt"
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/random"
	"fs1/common/timeop"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wmon"
	"fs1/lobbyd/wredis"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"slices"
	"sync"
	"sync/atomic"
	"testing"
	"time"
)

func TestSpawnAdvStage(t *testing.T) {
	// first stage
	myAdv := &genv.FAdv{
		FAdvCommon: genv.FAdvCommon{
			Difficulty:       1,
			IsNewStage:       true,
			CurrentStageRow:  cms.GetFirstStage(),
			CurrentStageTime: timeop.UnixSecNow(),
			CurrentStageRng:  random.NewUnlocked(),
		},
	}

	// dummy
	myInven := genv.NewInventory()

	yard := wmon.TestSpawnForStageByAdv(myAdv, nil, myInven)
	if yard.Err != nil {
		t.Fatalf(color.Red("stage %d: %v"), myAdv.CurrentStageRow.No, yard.Err)
	}
	if len(yard.SpawnWaves) == 0 {
		t.Fatalf(color.Red("stage %d: empty spawn"), myAdv.CurrentStageRow.No)
	}

	for {
		nr, wrap := cms.GetNextStage(myAdv.CurrentStageRow, myAdv.Difficulty)
		if wrap {
			myAdv.Difficulty++
		}
		row := nr

		if gVeryVerbose {
			t.Logf(color.Yellow("area %d(difficulty %d) stage %d - my difficulty %d"),
				row.AdvAreaNo, row.AdvAreaNoRow.OpenDifficulty, row.No, myAdv.Difficulty)
		}

		myAdv.CurrentStageRow = row
		myAdv.CurrentStageTime = timeop.UnixSecNow()
		myAdv.CurrentStageRng = random.NewUnlocked()

		yard := wmon.TestSpawnForStageByAdv(myAdv, nil, myInven)

		if yard.Err != nil {
			t.Fatalf(color.Red("stage %d: %v"), myAdv.CurrentStageRow.No, yard.Err)
		}
		if len(yard.SpawnWaves) == 0 {
			t.Fatalf(color.Red("stage %d: empty spawn"), myAdv.CurrentStageRow.No)
		}

		t.Run(fmt.Sprintf("VerifyWaveModeD%dStage%d", myAdv.Difficulty, row.No), func(t *testing.T) {
			if err := testWaveMode(row, yard.SpawnWaves); err != nil {
				t.Fatalf("%v", err)
			}
		})

		for i, waveRow := range row.AdvWaveNoRows {
			if waveRow.WaveType != cms.WaveTypeAreaBoss {
				continue
			}
			name := fmt.Sprintf("VerifyBossD%dS%dW%d", myAdv.Difficulty, row.No, waveRow.No)
			t.Run(name, func(t *testing.T) {
				if err := testBossWave(waveRow, &yard.SpawnWaves[i]); err != nil {
					t.Fatalf("%v", err)
				}
			})
		}

		myAdv.CurrentStageRng.RestoreSeed()
		yard2 := wmon.TestSpawnForStageByAdv(myAdv, nil, myInven)

		if yard2.Err != nil {
			t.Fatalf(color.Red("stage %d: %v"), myAdv.CurrentStageRow.No, yard.Err)
		}

		if !slices.EqualFunc(yard.SpawnWaves, yard2.SpawnWaves, func(s1, s2 co.FSpawnWave) bool {
			return slices.EqualFunc(s1.Monsters, s2.Monsters, func(s11, s22 co.FMonSpawn) bool {
				return s11.No == s22.No
			})
		}) {
			t.Fatal(color.Red("different spawns"))
		}

		if myAdv.Difficulty == 10 {
			break
		}
	}
}

func TestPlayAdventures(t *testing.T) {
	k, err := prepareGuestToPlay("")
	defer removeKaijuFromDb(k)

	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k.AdvCreate()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("adv start: %v"), k.GetLastErr())
	}

	myAdv := k.GetAdv()
	if !hasAdvStageAnySpawn(k) {
		t.Fatal(color.Red("no spawn in the first stage"))
	}

	stageNo := myAdv.CurrentStageRow.No
	k.AdvLose(stageNo, cms.AdvWaveNoInvalid)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("adv lose: %v"), k.GetLastErr())
	}
	if k.GetAdv().CurrentStageRow.No != stageNo {
		t.Fatal(color.Red("1st stage after lose is not the same"))
	}
	if !hasAdvStageAnySpawn(k) {
		t.Fatal(color.Red("no spawn in the first stage after lose"))
	}

	k2, err := prepareGuestToPlay(k.DeviceId())
	if err != nil {
		t.Fatalf(color.Red("second quest: %v"), err)
	}

	myAdv2 := k2.GetAdv()

	if stageNo != myAdv2.CurrentStageRow.No {
		t.Fatal(color.Red("unexpected stage progress"))
	}

	if !slices.EqualFunc(myAdv.CurrentStageSpawns, myAdv2.CurrentStageSpawns,
		func(s1, s2 co.FSpawnWave) bool {
			return slices.EqualFunc(s1.Monsters, s2.Monsters, func(s11, s22 co.FMonSpawn) bool {
				return s11.No == s22.No
			})
		}) {
		t.Fatal(color.Red("different spawns"))
	}

	if err := winDifficultyUp(k2, t, cms.AdvTypeHero); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	t.Logf(color.Green("progressed back to stage %d"), myAdv2.CurrentStageRow.No)
}

func TestMateAdventures(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	oldLimitAmount := cms.MateAdvDropDailyLimitArr[0].LimitAmount
	cms.MateAdvDropDailyLimitArr[0].LimitAmount = 10
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
		cms.MateAdvDropDailyLimitArr[0].LimitAmount = oldLimitAmount
	}()

	k, err := prepareDevToPlay()
	defer removeKaijuFromDb(k)

	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k.AdvCreateWithType(cms.AdvTypeHero)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("hero adv start: %v"), k.GetLastErr())
	}

	k.AdvCreateWithType(cms.AdvTypeMate)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mate adv start: %v"), k.GetLastErr())
	}

	if err := kaiju.CheatToUnlock(k, cms.MateAdvUnlockRow); err != nil {
		t.Fatalf(color.Red("unlock mate adv: %v"), err)
	}

	if err := winDifficultyUp(k, t, cms.AdvTypeHero); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	myAdv := k.Store().MateReg.Adv
	if !hasMateAdvStageAnySpawn(k) {
		t.Fatal(color.Red("no spawn in the first stage"))
	}

	stageNo := myAdv.CurrentStageRow.No
	k.AdvLoseWithType(cms.AdvTypeMate, stageNo, cms.AdvWaveNoInvalid)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("adv lose: %v"), k.GetLastErr())
	}
	if k.GetAdv().CurrentStageRow.No != stageNo {
		t.Fatal(color.Red("1st stage after lose is not the same"))
	}
	if !hasMateAdvStageAnySpawn(k) {
		t.Fatal(color.Red("no spawn in the first stage after lose"))
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("second quest: %v"), err)
	}

	myAdv2 := k2.Store().MateReg.Adv

	if stageNo != myAdv2.CurrentStageRow.No {
		t.Fatal(color.Red("unexpected stage progress"))
	}

	if !slices.EqualFunc(myAdv.CurrentStageSpawns, myAdv2.CurrentStageSpawns,
		func(s1, s2 co.FSpawnWave) bool {
			return slices.EqualFunc(s1.Monsters, s2.Monsters, func(s11, s22 co.FMonSpawn) bool {
				return s11.No == s22.No
			})
		}) {
		t.Fatal(color.Red("different spawns"))
	}

	beforeDifficulty := myAdv2.Difficulty

	if err := winDifficultyUp(k2, t, cms.AdvTypeMate); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k2.AdvMoveTo(cms.AdvTypeMate, beforeDifficulty, cms.GetFirstStageNo())
	if err := k2.GetLastErr(); err != nil {
		t.Fatalf(color.Red("adv move to first stage: %v"), err)
	}

	t.Logf(color.Green("progressed back to difficulty %d stage %d"),
		myAdv2.Difficulty, myAdv2.CurrentStageRow.No)

	k2.AdvWinWithType(cms.AdvTypeMate, myAdv2.CurrentStageRow.No, false)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("adv win: %v"), k.GetLastErr())
	}

	k3, err := prepareDevCloneToPlay(k2)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	myHeroAdv3 := k3.GetCommonAdv(cms.AdvTypeHero)

	t.Logf(color.Green("3 hero difficulty %d stage %d %s"),
		myHeroAdv3.Difficulty, myHeroAdv3.CurrentStageRow.No, myHeroAdv3.CurrentStageRow.Name)
}

func TestSwitchAdventures(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	k, err := prepareDevToPlay()
	defer removeKaijuFromDb(k)

	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k.AdvCreateWithType(cms.AdvTypeHero)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("hero adv start: %v"), k.GetLastErr())
	}

	k.AdvCreateWithType(cms.AdvTypeMate)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mate adv start: %v"), k.GetLastErr())
	}

	myHeroAdv := k.GetCommonAdv(cms.AdvTypeHero)

	t.Logf(color.Green("hero adv created: difficulty %d stage %d %s"),
		myHeroAdv.Difficulty, myHeroAdv.CurrentStageRow.No, myHeroAdv.CurrentStageRow.Name)

	myMateAdv := k.GetCommonAdv(cms.AdvTypeMate)
	t.Logf(color.Green("mate adv created: difficulty %d stage %d %s"),
		myMateAdv.Difficulty, myMateAdv.CurrentStageRow.No, myMateAdv.CurrentStageRow.Name)

	if err := kaiju.CheatToUnlock(k, cms.MateAdvUnlockRow); err != nil {
		t.Fatalf(color.Red("unlock mate adv: %v"), err)
	}

	if err := winDifficultyUp(k, t, cms.AdvTypeHero); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if err := winDifficultyUp(k, t, cms.AdvTypeMate); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if err := winDifficultyUp(k, t, cms.AdvTypeMate); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k.AdvWinWithType(cms.AdvTypeMate, myMateAdv.CurrentStageRow.No, false)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("adv win: %v"), k.GetLastErr())
	}

	t.Logf(color.Green("1 hero difficulty %d stage %d %s"),
		myHeroAdv.Difficulty, myHeroAdv.CurrentStageRow.No, myHeroAdv.CurrentStageRow.Name)

	t.Logf(color.Green("1 mate difficulty %d stage %d %s"),
		myMateAdv.Difficulty, myMateAdv.CurrentStageRow.No, myMateAdv.CurrentStageRow.Name)

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if err := winDifficultyUp(k2, t, cms.AdvTypeMate); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	myHeroAdv2 := k2.GetCommonAdv(cms.AdvTypeHero)
	myMateAdv2 := k2.GetCommonAdv(cms.AdvTypeMate)

	t.Logf(color.Green("2 hero difficulty %d stage %d %s"),
		myHeroAdv2.Difficulty, myHeroAdv2.CurrentStageRow.No, myHeroAdv2.CurrentStageRow.Name)

	t.Logf(color.Green("2 mate difficulty %d stage %d %s"),
		myMateAdv2.Difficulty, myMateAdv2.CurrentStageRow.No, myMateAdv2.CurrentStageRow.Name)

	k3, err := prepareDevCloneToPlay(k2)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	myHeroAdv3 := k3.GetCommonAdv(cms.AdvTypeHero)
	myMateAdv3 := k3.GetCommonAdv(cms.AdvTypeMate)

	t.Logf(color.Green("3 hero difficulty %d stage %d %s"),
		myHeroAdv3.Difficulty, myHeroAdv3.CurrentStageRow.No, myHeroAdv3.CurrentStageRow.Name)

	t.Logf(color.Green("3 mate difficulty %d stage %d %s"),
		myMateAdv3.Difficulty, myMateAdv3.CurrentStageRow.No, myMateAdv3.CurrentStageRow.Name)
}

// go test . -v -run ^TestSettleMateAdvRankingSingle$ -long
// set gconf.GameRule.MateAdvRankingInCluster = false to test
func TestSettleMateAdvRankingSingle(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	settleKey := wredis.MakeMateAdvRankingSettleKey(1)
	_, err := wredis.HGetInt(settleKey, wredis.GResetCounterField)
	if err != nil {
		t.Fatalf(color.Red("get reset counter: %v"), err)
	}

	k, err := prepareSettleAdvWithType(0, cms.AdvTypeMate)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	if err := triggerSettleMateAdvAndValidateEnd(t, false); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if err := checkInAndValidateNewMail(k, cms.RankingTypeMateStage, t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("win again: %v"), k.GetLastErr())
	}
	if err := triggerSettleMateAdvAndValidateEnd(t, false); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if err := checkInAndValidateNewMail(k, cms.RankingTypeMateStage, t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
}

// go test . -v -run ^TestSettleMateAdvRankingSingleInCluster$ -long
// set gconf.GameRule.MateAdvRankingInCluster = true to test
func TestSettleMateAdvRankingSingleInCluster(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	settleKey := wredis.MakeRankingSettleClusterKey(
		wredis.MakeClusterRankingName(cms.RankingTypeMateStage), 1)
	_, err := wredis.HGetInt(settleKey, wredis.GResetCounterField)
	if err != nil {
		t.Fatalf(color.Red("get reset counter: %v"), err)
	}

	k, err := prepareSettleAdvWithType(0, cms.AdvTypeMate)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	if err := triggerSettleMateAdvAndValidateEnd(t, true); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if err := checkInAndValidateNewMail(k, cms.RankingTypeMateStage, t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("win again: %v"), k.GetLastErr())
	}
	if err := triggerSettleMateAdvAndValidateEnd(t, true); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if err := checkInAndValidateNewMail(k, cms.RankingTypeMateStage, t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
}

// go test . -v -run ^TestSettleMateAdvRankingMany$ -long
func TestSettleMateAdvRankingMany(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	countKaiju := cms.RankerCountToSettle[cms.RankingTypeMateStage] + 10
	kaijuArr := make([]*kaiju.FKaiju, countKaiju)
	var failCount atomic.Int32
	var wg sync.WaitGroup

	t.Logf("%v creating %d kaiju", nowString(), countKaiju)

	for i := range kaijuArr {
		wg.Add(1)
		index := i
		go func(index int) {
			defer wg.Done()
			var err error
			kaijuArr[index], err = prepareSettleAdvWithType(index, cms.AdvTypeMate)
			if err != nil {
				failCount.Add(1)
			}
		}(index)
	}
	wg.Wait()

	if !gKeepTestDb {
		defer func() {
			for _, k := range kaijuArr {
				if k != nil {
					removeKaijuFromDb(k)
				}
			}
		}()
	}

	if failCount.Load() > 0 {
		t.Fatal(color.Red("prepare kaiju failed"))
	}

	if err := triggerSettleMateAdvAndValidateEnd(t, false); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	for i := range kaijuArr {
		if err := checkInAndValidateNewMail(kaijuArr[i], cms.RankingTypeMateStage, t); err != nil {
			t.Fatalf(color.Red("%d: %v"), i, err)
		}
	}

	if err := triggerSettleMateAdvAndValidateEnd(t, false); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	for i := range kaijuArr {
		if err := checkInAndValidateNewMail(kaijuArr[i], cms.RankingTypeMateStage, t); err != nil {
			t.Fatalf(color.Red("%d: %v"), i, err)
		}
	}
}

// go test . -v -run ^TestSettleMateAdvRankingManyInCluster$ -long
func TestSettleMateAdvRankingManyInCluster(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	countKaiju := cms.RankerCountToSettle[cms.RankingTypeMateStage] + 10
	kaijuArr := make([]*kaiju.FKaiju, countKaiju)
	var failCount atomic.Int32
	var wg sync.WaitGroup

	t.Logf("%v creating %d kaiju", nowString(), countKaiju)

	for i := range kaijuArr {
		wg.Add(1)
		index := i
		go func(index int) {
			defer wg.Done()
			var err error
			kaijuArr[index], err = prepareSettleAdvWithType(index, cms.AdvTypeMate)
			if err != nil {
				failCount.Add(1)
			}
		}(index)
	}
	wg.Wait()

	if !gKeepTestDb {
		defer func() {
			for _, k := range kaijuArr {
				if k != nil {
					removeKaijuFromDb(k)
				}
			}
		}()
	}

	if failCount.Load() > 0 {
		t.Fatal(color.Red("prepare kaiju failed"))
	}

	if err := triggerSettleMateAdvAndValidateEnd(t, true); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	for i := range kaijuArr {
		if err := checkInAndValidateNewMail(kaijuArr[i], cms.RankingTypeMateStage, t); err != nil {
			t.Fatalf(color.Red("%d: %v"), i, err)
		}
	}

	if err := triggerSettleMateAdvAndValidateEnd(t, true); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	for i := range kaijuArr {
		if err := checkInAndValidateNewMail(kaijuArr[i], cms.RankingTypeMateStage, t); err != nil {
			t.Fatalf(color.Red("%d: %v"), i, err)
		}
	}
}

func hasAdvStageAnySpawn(k *kaiju.FKaiju) bool {
	myAdv := k.GetAdv()
	for _, wave := range myAdv.CurrentStageSpawns {
		if len(wave.Monsters) > 0 {
			return true
		}
	}
	return false
}

func hasMateAdvStageAnySpawn(k *kaiju.FKaiju) bool {
	myAdv := k.Store().MateReg.Adv
	for _, wave := range myAdv.CurrentStageSpawns {
		if len(wave.Monsters) > 0 {
			return true
		}
	}
	return false
}

func winDifficultyUp(k *kaiju.FKaiju, t *testing.T, advType cms.EAdvType) error {
	myAdv := k.GetCommonAdv(advType)
	startDifficulty := myAdv.Difficulty

	i := 0

	for {
		stageNo := myAdv.CurrentStageRow.No
		newDifficulty := myAdv.Difficulty

		if newDifficulty > startDifficulty {
			break
		}

		stageName := myAdv.CurrentStageRow.Name

		k.AdvWinWithType(advType, stageNo, false)
		if k.GetLastErr() != nil {
			return fmt.Errorf("adv win: %v", k.GetLastErr())
		}

		packet := k.LastL2cPacket().(*l2c.FAdvWin)

		const logDrop = false

		if advType == cms.AdvTypeMate && logDrop {
			if len(packet.Reward.OkItems) > 0 {
				t.Logf(color.Green("%v %s drop items count: %d"), nowString(), stageName,
					len(packet.Reward.OkItems))
			} else {
				t.Logf("%v %s drop items count: %d", nowString(), stageName, len(packet.Reward.OkItems))
			}
			for _, item := range packet.Reward.OkItems {
				row := cms.Item[item.No]
				t.Logf("%v No %d Name %s Amount %d", nowString(), item.No, row.Name, item.Amount)
			}

			limit := k.Store().MateReg.Adv.DropDailyLimit
			t.Logf("%v daily drop limit: %d", nowString(), len(limit.DropCounts))
			for packNo, count := range limit.DropCounts {
				packRow := cms.MateAdvDropDailyLimitPack[packNo]
				t.Logf("%v No %d Name %s Count %d", nowString(), packNo, packRow.Text, count)
			}
		}

		i++
		if i == 1000 {
			return fmt.Errorf("win never ends")
		}
	}

	stageNo := myAdv.CurrentStageRow.No
	k.AdvLoseWithType(advType, stageNo, cms.AdvWaveNoInvalid)
	return k.GetLastErr()
}

func winToNextArea(k *kaiju.FKaiju) error {
	myAdv := k.GetAdv()
	startAreaNo := myAdv.CurrentStageRow.AdvAreaNo

	i := 0

	for {
		stageNo := myAdv.CurrentStageRow.No
		newAreaNo := myAdv.CurrentStageRow.AdvAreaNo

		if newAreaNo > startAreaNo {
			break
		}

		k.AdvWin(stageNo, false)
		if k.GetLastErr() != nil {
			return fmt.Errorf("adv win: %v", k.GetLastErr())
		}

		i++
		if i == 1000 {
			return fmt.Errorf("win never ends")
		}
	}

	return nil
}

func testWaveMode(stage *cms.FAdvStageRow, waves []co.FSpawnWave) error {
	for i, wave := range waves {
		var common, unique, boss int
		canBeBoss := stage.AdvWaveNoRows[i].WaveType == cms.WaveTypeAreaBoss
		for _, mon := range wave.Monsters {
			if mon.Rarity == cms.MonRarityUnique {
				unique++
				continue
			}
			if canBeBoss {
				if isMonAreaBoss(mon.No) {
					boss++
				} else {
					common++
				}
			} else {
				common++
			}
		}
		switch wave.Combat {
		case cms.WaveCombatNormal:
			if unique > 0 || boss > 0 {
				return fmt.Errorf("normal wave has unique or boss")
			}
		case cms.WaveCombatTimeAttackUnique:
			if boss > 0 || unique == 0 {
				return fmt.Errorf("unique wave has no unique or has boss")
			}
		case cms.WaveCombatTimeAttackBoss:
			if unique > 0 || boss == 0 {
				return fmt.Errorf("boss wave has no boss or has unique")
			}
		}
	}
	return nil
}

func testBossWave(wave *cms.FAdvWaveRow, spawn *co.FSpawnWave) error {
	if wave.UseFixPosition {
		// only test when all monsters are in the separate positions
		// and all monsters are not required to find
		spawnPack := wave.MonSpawnPackNoRow
		if spawnPack == nil {
			return nil
		}
		for i, spawn := range spawnPack.MonSpawnNoRows {
			if i+1 != int(spawn.FixPosition) {
				return nil
			}
			if spawn.MonNoRow.MonToFindNoRow != nil {
				return nil
			}
		}
		if len(spawn.Monsters) != len(spawnPack.MonSpawnNoRows) {
			return fmt.Errorf("boss wave has not all monsters")
		}

	} else {
		// new stage always returns one monster
		if len(spawn.Monsters) != 1 {
			return fmt.Errorf("boss wave has not one monster")
		}
	}
	return nil
}

func isMonAreaBoss(no cms.FMonNo) bool {
	for _, boss := range cms.AreaBossMap {
		if boss.Spawn.MonNo == no {
			return true
		}
	}
	return false
}

func prepareSettleAdvWithType(winCount int, advType cms.EAdvType) (*kaiju.FKaiju, error) {
	k, err := prepareDevToPlay()
	if err != nil {
		return nil, err
	}

	k.AdvCreateWithType(advType)

	myAdv := k.Store().MateReg.Adv

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.RankingUnlockRow) })
	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.MateAdvUnlockRow) })
	k.ContinueOnNoError(func() { k.SocialRegisterRanking() })
	k.ContinueOnNoError(func() { k.AdvWinWithType(advType, myAdv.CurrentStageRow.No, false) })
	k.ContinueOnNoError(func() { k.CheckInStatus() })

	for i := 0; i < winCount; i++ {
		k.ContinueOnNoError(func() { k.AdvWinWithType(advType, myAdv.CurrentStageRow.No, false) })
	}

	return k, tryClearMailbox(k)
}

func triggerSettleMateAdvAndValidateEnd(t *testing.T, inCluster bool) error {
	var settleKey string
	if inCluster {
		settleKey = wredis.MakeRankingSettleClusterKey(
			wredis.MakeClusterRankingName(cms.RankingTypeMateStage), 1)
	} else {
		settleKey = wredis.MakeMateAdvRankingSettleKey(1)
	}

	world.IncResetCounter(cms.ResetContentAdvWeekly)

	t.Logf("%v sleeping %v to wait for settlement", nowString(), gconf.AdvRanking.RefreshInterval)
	time.Sleep(gconf.AdvRanking.RefreshInterval)

	redisRc, err := wredis.HGetInt(settleKey, wredis.GResetCounterField)
	resetCounter := world.ResetCounter(cms.ResetContentAdvWeekly)
	if redisRc != resetCounter || err != nil {
		return fmt.Errorf("reset counter mismatch: %v != %v error %v", redisRc, resetCounter, err)
	}

	return nil
}

*/