package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/random"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wmon"
	"testing"
	"time"
)

var gTriedAreaBosses map[cms.FMonSpawnNo]bool = make(map[cms.FMonSpawnNo]bool)

func TestAdvScoreConversion(t *testing.T) {
	firstStageNo := cms.GetFirstStageNo()
	lastStageNo := cms.AdvStageArr[len(cms.AdvStageArr)-1].No
	startDifficulty := 1
	endDifficulty := int(cms.AdvDifficultyMax)

	scores := make([]uint64, 0, (endDifficulty-startDifficulty+1)*int(lastStageNo-firstStageNo+1))
	prevScore := uint64(0)
	for difficulty := startDifficulty; difficulty <= endDifficulty; difficulty++ {
		for stageNo := firstStageNo; stageNo <= lastStageNo; stageNo++ {
			score := wdb.ConvertToAdvScore(difficulty, stageNo)
			if score < prevScore {
				t.Fatalf("unexpected score %d <= %d", score, prevScore)
			}
			prevScore = score
			scores = append(scores, score)
		}
	}
}

func TestSameStageAdvScore(t *testing.T) {
	accountIds := make([]cms.FAccountId, 10)
	userIds := make([]cms.FUserId, 10)
	if !gKeepTestDb {
		defer func() {
			for i := 0; i < len(accountIds); i++ {
				accountId := accountIds[i]
				if !accountId.IsInvalid() {
					userId := userIds[i]
					removeTestAccount(accountId, userId)
				}
			}
		}()
	}

	for i := 0; i < len(accountIds); i++ {
		var err error
		if accountIds[i], userIds[i], err = createTestAccount(); err != nil {
			t.Fatalf(color.Red("cannot create test account: %v"), err)
		}
		nickname := random.Alphabet(12)
		err = wdb.RegisterNickname(userIds[i], nickname, cms.DefaultChatProfileImageRow.No)
		if err != nil {
			t.Fatalf(color.Red("register nickname: %v"), err)
		}
		if err = testCreateHero(userIds[i]); err != nil {
			t.Fatalf(color.Red("create hero: %v"), err)
		}
		if err = testGetCreateAdv(userIds[i]); err != nil {
			t.Fatalf(color.Red("get or create adv: %v"), err)
		}
		if err = testStartAdv(userIds[i]); err != nil {
			t.Fatalf(color.Red("start adv: %v"), err)
		}
		if err = testWinAdv(userIds[i], 1); err != nil {
			t.Fatalf(color.Red("win adv: %v"), err)
		}
		if err = testRegisterRanking(userIds[i]); err != nil {
			t.Fatalf(color.Red("register ranking: %v"), err)
		}
	}

	prevRank := 0

	for _, userId := range userIds {
		ownRank, err := wdb.GetAdvRank(userId)
		if err != nil {
			t.Fatalf(color.Red("get own adv rank unexpected: %v"), err)
		}
		if prevRank != 0 && ownRank.Rank <= prevRank {
			t.Fatalf(color.Red("unexpected rank %d >= %d"), ownRank.Rank, prevRank)
		}
		prevRank = ownRank.Rank
	}
}

func TestWdbAdv(t *testing.T) {
	accountId, userId, err := createTestAccount()
	if err != nil {
		t.Fatalf("cannot create test account: %v", err)
		return
	}

	if !gKeepTestDb {
		defer removeTestAccount(accountId, userId)
	}

	t.Run("GetCreateAdv", func(t *testing.T) {
		if err := testGetCreateAdv(userId); err != nil {
			t.Fatalf("%v", err)
		}
	})

	t.Run("StartAdv", func(t *testing.T) {
		if err := testStartAdv(userId); err != nil {
			t.Fatalf("%v", err)
		}
	})

	t.Run("FindSummonLoseAreaBoss", func(t *testing.T) {
		if err := testSummonLoseAreaBoss(userId); err != nil {
			t.Fatalf("%v", err)
		}
	})
}

func TestWdbHero(t *testing.T) {
	accountId, userId, err := createTestAccount()
	if err != nil {
		t.Fatalf("cannot create test account: %v", err)
		return
	}

	if !gKeepTestDb {
		defer removeTestAccount(accountId, userId)
	}

	_, err = wdb.GetUser(userId)
	if err == nil || !errors.Is(err, sql.ErrNoRows) {
		t.Fatalf("get hero unexpected: %v", err)
		return
	}

	err = wdb.CreateHero(userId)
	if err != nil {
		t.Fatalf("create hero unexpected: %v", err)
		return
	}

	dbHero, err := wdb.GetUser(userId)
	if err != nil {
		t.Fatalf("create hero unexpected: %v", err)
		return
	}

	if dbHero.LvRow.Lv != 1 {
		t.Fatalf("unexpected hero lv: %d", dbHero.LvRow.Lv)
	}
}

func testCreateHero(userId cms.FUserId) error {
	err := wdb.CreateHero(userId)
	if err != nil {
		return fmt.Errorf("create hero unexpected: %v", err)
	}

	return nil
}

func testRegisterRanking(userId cms.FUserId) error {
	if err := wdb.SetUserServerFlag(userId, genv.ServerFlagRegisteredRanking); err != nil {
		return fmt.Errorf("set hero server flag unexpected: %v", err)
	}

	return nil
}

func testGetCreateAdv(userId cms.FUserId) error {
	_, err := wdb.GetAdv(userId)
	if err == nil || !errors.Is(err, sql.ErrNoRows) {
		return fmt.Errorf("get adv unexpected: %v", err)
	}

	err = wdb.CreateAdv(userId)
	if err != nil {
		return fmt.Errorf("create adv unexpected: %v", err)
	}

	var myAdv *genv.FAdv
	myAdv, err = wdb.GetAdv(userId)
	if err != nil {
		return fmt.Errorf("get adv unexpected: %v", err)
	}

	// check default value of time
	// https://pkg.go.dev/time#Time.IsZero
	if myAdv.CurrentStageTime.Unix() != cms.DateTimeZeroUs {
		return fmt.Errorf("unexpected zero time in unix sec: %d", myAdv.CurrentStageTime.Unix())
	}

	if !myAdv.HighestStageTime.IsZero() || !myAdv.CurrentStageTime.IsZero() ||
		!myAdv.AreaBossEncounterTime.IsZero() {
		return fmt.Errorf("unexpected time zero value")
	}

	if myAdv.FoundMonMap == nil || len(myAdv.FoundMonMap) != 0 {
		return fmt.Errorf("get adv found mon unexpected: %v", err)
	}

	if myAdv.SummonStageTime.Unix() != cms.DateTimeZeroUs ||
		myAdv.SummonStageRow != nil || myAdv.SummonStageRng != nil {
		return fmt.Errorf("get adv summon unexpected: %v", err)
	}

	return nil
}

func testStartAdv(userId cms.FUserId) error {
	firstStage := cms.GetFirstStage()
	rng := random.NewUnlocked()

	dbAdv := &wdb.FAdvToStart{
		UserId:           userId,
		CurrentStageNo:   firstStage.No,
		CurrentStageTime: timeop.UnixSecNow(),
		CurrentStageSeed: rng.State(),
	}
	if err := wdb.StartAdv(dbAdv, cms.AdvTypeHero); err != nil {
		return fmt.Errorf("start adv unexpected: %v", err)
	}

	myAdv, _ := wdb.GetAdv(userId)
	if myAdv.CurrentStageTime.Unix() != dbAdv.CurrentStageTime.Unix() {
		return fmt.Errorf("stage time different %v != %v (%v != %v)",
			myAdv.CurrentStageTime, dbAdv.CurrentStageTime,
			myAdv.CurrentStageTime.Unix(), dbAdv.CurrentStageTime.Unix())
	}

	return nil
}

func testWinAdv(userId cms.FUserId, winCount int) error {
	curStageRow := cms.GetFirstStage()
	curDifficulty := 1

	nextStageRow := curStageRow
	nextDifficulty := curDifficulty

	for i := 1; i < winCount; i++ {
		curStageRow = nextStageRow
		curDifficulty = nextDifficulty

		row, wrap := cms.GetNextStage(curStageRow, curDifficulty)
		if wrap {
			nextDifficulty++
		}
		nextStageRow = row
	}

	dbAdv := &wdb.FAdvToWinHigh{
		FAdvToWin: &wdb.FAdvToWin{
			UserId:           userId,
			Difficulty:       nextDifficulty,
			CurrentStageNo:   nextStageRow.No,
			CurrentStageTime: timeop.UnixSecNow(),
			CurrentStageSeed: random.NewUnlocked().State(),
			IsNewArea:        false,
			AdvType:          cms.AdvTypeHero,
		},
		HighestStageNo:   curStageRow.No,
		HighestStageTime: time.Now(),
		HighestDiff:      curDifficulty,
		HighestScore:     wdb.ConvertToAdvScore(curDifficulty, curStageRow.No),
	}

	return wdb.WinAdvRecordHighest(dbAdv)
}

func testSummonLoseAreaBoss(userId cms.FUserId) error {
	boss := pickRandomAreaBoss()

	dbBoss := &wdb.FAreaBossToFind{
		UserId:   userId,
		FindTime: timeop.UnixSecNow(),
		MonNo:    boss.Spawn.MonNo,
		Way:      cms.WayToStageFind,
	}

	if err := wdb.FindAreaBoss(dbBoss); err != nil {
		return err
	}

	rng := random.NewUnlocked()

	dbBoss2 := &wdb.FAreaBossToSummon{
		UserId:      userId,
		StageNo:     boss.Wave.AdvStageNo,
		StageTime:   timeop.UnixSecNow(),
		StageSeed:   rng.State(),
		RepeatCount: 100,
	}

	if err := wdb.SummonAreaBoss(dbBoss2); err != nil {
		return err
	}

	myAdv, _ := wdb.GetAdv(userId)
	myHero := genv.NewUser()
	myHero.MasekiAlchemy = genv.NewMasekiAlchemy()
	yard := wmon.SpawnForStageBySummon(myAdv, myHero, genv.NewInventory())
	if yard.Err != nil {
		return yard.Err
	}

	return wdb.LoseAreaBoss(userId)
}

func pickRandomAreaBoss() *cms.FAreaBoss {
RETRY:
	for {
		findSeq := random.Intn(len(cms.AreaBossMap))
		var boss *cms.FAreaBoss
		for _, elem := range cms.AreaBossMap {
			if findSeq == 0 {
				boss = elem
				break
			}
			findSeq--
		}
		if gTriedAreaBosses[boss.Spawn.No] {
			continue RETRY
		} else {
			gTriedAreaBosses[boss.Spawn.No] = true
			return boss
		}
	}
}
*/
