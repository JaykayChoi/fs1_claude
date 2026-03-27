package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*

import (
	"fmt"
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/num"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/world"
	"fs1/lobbyd/wredis"
	"fs1/proto/l2c"
	"math"
	"sync"
	"sync/atomic"
	"testing"
	"time"
)

type fKaijuCombatTry struct {
	kaiju1 int
	kaiju2 int
	isWin  bool
	rtype  cms.ERankingType
}

var gArenaRankingTypesToSettle = []cms.ERankingType{
	cms.RankingTypeArenaGirlDaily,
	cms.RankingTypeArenaGirlWeekly,
	cms.RankingTypeArenaLordDaily,
	cms.RankingTypeArenaLordWeekly,
}

var gArenaResetContentsToSettle = []cms.EResetContent{
	cms.ResetContentArenaDaily,
	cms.ResetContentArenaWeekly,
	cms.ResetContentArenaDaily,
	cms.ResetContentArenaWeekly,
}

func TestArena(t *testing.T) {
	if !gconf.IsToggleContentOn(cms.ToggleContentArena) {
		t.Log("arena is off")
		return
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

	girlCombatPower := float64(10000)
	lordCombatPower := float64(20000)

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.RankingUnlockRow) })
	k.ContinueOnNoError(func() { k.SocialRegisterRanking() })
	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.ArenaUnlockRow) })
	k.ContinueOnNoError(func() { k.PvpArenaRegister(girlCombatPower, lordCombatPower) })
	k.ContinueOnNoError(func() { k.SocialLookupPlayer(k.UserId()) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("lookup player: %v"), k.GetLastErr())
	}

	lp := k.LastL2cPacket().(*l2c.FSocialLookupPlayer)
	if lp.Basic.ServerFlag&genv.ServerFlagRegisteredArena == 0 {
		t.Fatalf(color.Red("server flag is not set for arena: %v"), lp.Basic.ServerFlag)
	}
	if lp.Basic.GirlCombatPower != girlCombatPower {
		t.Fatalf(color.Red("combat power mismatch: %v != %v"),
			lp.Basic.GirlCombatPower, girlCombatPower)
	}
	if lp.Basic.LordCombatPower != lordCombatPower {
		t.Fatalf(color.Red("combat power mismatch: %v != %v"),
			lp.Basic.LordCombatPower, lordCombatPower)
	}

	k2, _ := prepareDevCloneToPlay(k)
	myHero := k2.GetHero()
	if myHero.RegServer.ServerFlag&genv.ServerFlagRegisteredArena == 0 {
		t.Fatalf(color.Red("server flag is not set when re-login: %v"), myHero.RegServer.ServerFlag)
	}
	if myHero.GirlCombatPower != girlCombatPower {
		t.Fatalf(color.Red("combat power mismatch when re-login: %v != %v"),
			myHero.GirlCombatPower, girlCombatPower)
	}
	if myHero.LordCombatPower != lordCombatPower {
		t.Fatalf(color.Red("combat power mismatch when re-login: %v != %v"),
			myHero.LordCombatPower, lordCombatPower)
	}
}

func TestAdvCombatPower(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	girlCombatPower := float64(9999)
	lordCombatPower := float64(19999)

	k.ContinueOnNoError(func() { k.AdvCreate() })

	k.ContinueOnNoError(func() {
		k.AdvWinWithCombatPower(k.GetAdv().CurrentStageRow.No, false, girlCombatPower, lordCombatPower)
	})

	k2, _ := prepareDevCloneToPlay(k)
	myHero := k2.GetHero()
	if myHero.GirlCombatPower != girlCombatPower {
		t.Fatalf(color.Red("combat power mismatch when re-login: %v != %v"),
			myHero.GirlCombatPower, girlCombatPower)
	}
	if myHero.LordCombatPower != lordCombatPower {
		t.Fatalf(color.Red("combat power mismatch when re-login: %v != %v"),
			myHero.LordCombatPower, lordCombatPower)
	}
}

// go test . -v -run ^TestArenaCandidates$ -long
func TestArenaCandidates(t *testing.T) {
	if !gconf.IsToggleContentOn(cms.ToggleContentArena) {
		t.Log("arena is off")
		return
	}

	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	rtype := cms.RankingTypeArenaLordWeekly
	rankingPackRow := cms.RankingPackRowsByType[rtype]
	arenaPackRow := rankingPackRow.ArenaPackNoRow
	arenaListPackRow := arenaPackRow.ArenaListPackNoRow
	ticketItemRow := arenaPackRow.ContentTicketNoRow.TicketItemNoRow

	oldEnabled := gconf.AntiHack.PunishEnabled
	gconf.AntiHack.PunishEnabled = false

	newRematchCooldown := int32(2)
	oldRematchCooldown := arenaListPackRow.RematchCooldown
	arenaListPackRow.RematchCooldown = newRematchCooldown
	defer func() {
		gconf.AntiHack.PunishEnabled = oldEnabled
		arenaListPackRow.RematchCooldown = oldRematchCooldown
	}()

	world.IncResetCounter(cms.ResetContentArenaDaily)

	countKaiju := math.MaxInt
	for _, row := range arenaListPackRow.ArenaListNoRows {
		countKaiju = num.Min(countKaiju, int(row.Total))
	}

	var err error
	kaijuArr := make([]*kaiju.FKaiju, countKaiju)

	if !gKeepTestDb {
		defer func() {
			for _, k := range kaijuArr {
				if k != nil {
					removeKaijuFromDb(k)
				}
			}
		}()
	}

	for i := range countKaiju {
		kaijuArr[i], err = prepareSettleArena(i)
		if err != nil {
			t.Fatalf(color.Red("prepare kaiju %d failed: %v"), i, err)
		}
	}

	waitDuration := gconf.ClusterRanking.RefreshInterval + time.Millisecond*100
	t.Logf("%v sleeping %v to wait to refresh ranking", nowString(), waitDuration)
	time.Sleep(waitDuration)

	for i := range kaijuArr {
		k := kaijuArr[i]
		myArena := k.GetHero().Pvp.Arena
		k.PvpArenaHome()
		k.ContinueOnNoError(func() { k.CheatItem(ticketItemRow.No, 100) })
		k.ContinueOnNoError(func() { k.PvpArenaGetCandidates(rtype) })
		if len(myArena.Candidates) != countKaiju-1 {
			t.Fatalf(color.Red("k%d expected %d candidates, got %d for %d"), i,
				countKaiju-1, len(myArena.Candidates), k.UserId())
		}
	}

	testRecord0 := &fKaijuCombatTry{0, 1, true, rtype}
	k0Arena := kaijuArr[0].GetHero().Pvp.Arena
	combatArena(t, testRecord0, kaijuArr)

	if len(k0Arena.Candidates) != countKaiju-2 {
		t.Fatalf(color.Red("k0 expected %d candidates, got %d"), countKaiju-2, len(k0Arena.Candidates))
	}

	testRecord0.kaiju2 = 2
	combatArena(t, testRecord0, kaijuArr)

	if len(k0Arena.Candidates) != countKaiju-3 {
		t.Fatalf(color.Red("k0 expected %d candidates, got %d"), countKaiju-2, len(k0Arena.Candidates))
	}

	cooldownDuration := time.Duration(newRematchCooldown+1) * time.Second
	time.Sleep(cooldownDuration)
	t.Logf("%v sleeping %v to wait rematch cooldown", nowString(), cooldownDuration)

	testRecord0.kaiju2 = 3
	combatArena(t, testRecord0, kaijuArr)
	// two can be rematched, one cannot
	if len(k0Arena.Candidates) != countKaiju-2 {
		t.Fatalf(color.Red("k0 expected %d candidates, got %d"), countKaiju-2, len(k0Arena.Candidates))
	}

	testRecord4 := &fKaijuCombatTry{4, 1, false, rtype}
	k4Arena := kaijuArr[4].GetHero().Pvp.Arena
	combatArena(t, testRecord4, kaijuArr)
	// two can be rematched, one cannot
	if len(k4Arena.Candidates) != countKaiju-2 {
		t.Fatalf(color.Red("k4 expected %d candidates, got %d"), countKaiju-2, len(k4Arena.Candidates))
	}

	testRecord0.kaiju2 = 4
	onlyStartCombatArena(t, testRecord0, kaijuArr)

	k0Clone, _ := prepareDevCloneToPlay(kaijuArr[0])
	k0Clone.ContinueOnNoError(func() { k0Clone.PvpArenaHome() })
	kaijuArr[4].PvpArenaHome()

	logArenaRecords(k0Clone, t, rtype, 4)
	logArenaRecords(kaijuArr[4], t, rtype, 2)
}

// go test . -v -run ^TestArenaRevenge$ -long
func TestArenaRevenge(t *testing.T) {
	if !gconf.IsToggleContentOn(cms.ToggleContentArena) {
		t.Log("arena is off")
		return
	}

	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	rtype := cms.RankingTypeArenaLordWeekly
	rankingPackRow := cms.RankingPackRowsByType[rtype]
	arenaPackRow := rankingPackRow.ArenaPackNoRow
	arenaListPackRow := arenaPackRow.ArenaListPackNoRow
	ticketItemRow := arenaPackRow.ContentTicketNoRow.TicketItemNoRow

	oldEnabled := gconf.AntiHack.PunishEnabled
	gconf.AntiHack.PunishEnabled = false

	newRematchCooldown := int32(2)
	oldRematchCooldown := arenaListPackRow.RematchCooldown
	arenaListPackRow.RematchCooldown = newRematchCooldown
	defer func() {
		gconf.AntiHack.PunishEnabled = oldEnabled
		arenaListPackRow.RematchCooldown = oldRematchCooldown
	}()

	world.IncResetCounter(cms.ResetContentArenaDaily)

	countKaiju := 2

	var err error
	kaijuArr := make([]*kaiju.FKaiju, countKaiju)

	if !gKeepTestDb {
		defer func() {
			for _, k := range kaijuArr {
				if k != nil {
					removeKaijuFromDb(k)
				}
			}
		}()
	}

	for i := range countKaiju {
		kaijuArr[i], err = prepareSettleArena(i)
		if err != nil {
			t.Fatalf(color.Red("prepare kaiju %d failed: %v"), i, err)
		}
	}

	waitDuration := gconf.ClusterRanking.RefreshInterval + time.Millisecond*100
	t.Logf("%v sleeping %v to wait to refresh ranking", nowString(), waitDuration)
	time.Sleep(waitDuration)

	for i := range kaijuArr {
		k := kaijuArr[i]
		myArena := k.GetHero().Pvp.Arena
		k.PvpArenaHome()
		k.ContinueOnNoError(func() { k.CheatItem(ticketItemRow.No, 100) })
		k.ContinueOnNoError(func() { k.PvpArenaGetCandidates(rtype) })
		if len(myArena.Candidates) != countKaiju-1 {
			t.Fatalf(color.Red("k%d expected %d candidates, got %d for %d"), i,
				countKaiju-1, len(myArena.Candidates), k.UserId())
		}
	}

	testRecord := &fKaijuCombatTry{0, 1, true, rtype}
	k0 := kaijuArr[0]
	k0Arena := k0.GetHero().Pvp.Arena
	combatArena(t, testRecord, kaijuArr)

	if len(k0Arena.Candidates) != countKaiju-2 {
		t.Fatalf(color.Red("k0 expected %d candidates, got %d"), countKaiju-2, len(k0Arena.Candidates))
	}

	testRecord.kaiju1 = 1
	testRecord.kaiju2 = 0
	combatArena(t, testRecord, kaijuArr)

	k0.PvpArenaHome()

	logArenaRecords(k0, t, rtype, 2)

	oppId := kaiju.PickArenaRevengeTarget(k0, rtype)
	if oppId.IsInvalid() {
		t.Fatalf(color.Red("k0 expected a revenge target: %v"), k0.GetLastErr())
	}

	k0.PvpArenaEnterByOppId(oppId)
	k0.ContinueOnNoError(func() { k0.PvpArenaWin() })
	if err := k0.GetLastErr(); err != nil {
		t.Fatalf(color.Red("k0 failed to revenge: %v"), err)
	}

	k0.PvpArenaHome()
	logArenaRecords(k0, t, rtype, 3)

	kaijuArr[1].PvpArenaHome()
	logArenaRecords(kaijuArr[1], t, rtype, 2)
}

// go test . -v -run ^TestSettleArenaRankingMany$ -long
func TestSettleArenaRankingMany(t *testing.T) {
	oldEnabled := gconf.AntiHack.PunishEnabled
	gconf.AntiHack.PunishEnabled = false
	defer func() {
		gconf.AntiHack.PunishEnabled = oldEnabled
	}()

	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	if !gconf.IsToggleContentOn(cms.ToggleContentArena) {
		t.Log("arena is off")
		return
	}

	countKaiju := cms.RankerCountToSettle[cms.RankingTypeArenaGirlWeekly] + 10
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
			kaijuArr[index], err = prepareSettleArena(index)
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

	t.Run("AfterRegister", func(t *testing.T) {
		testAfterRegister(t, kaijuArr)
	})

	if err := triggerSettleArenaAndValidateEnd(t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	for i := range kaijuArr {
		for j, rtype := range gArenaRankingTypesToSettle {
			if j == 0 {
				if err := checkInAndValidateNewMailNoClear(kaijuArr[i], rtype, t); err != nil {
					t.Fatalf(color.Red("%d: %v"), i, err)
				}
			} else {
				if !hasRankingRewardMail(kaijuArr[i], rtype, t) {
					t.Fatalf(color.Red("%d: no ranking reward mail for %v"), i, rtype)
				}
			}
		}
		tryClearMailbox(kaijuArr[i])
	}

	if err := triggerSettleArenaAndValidateEnd(t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	for i := range kaijuArr {
		for j, rtype := range gArenaRankingTypesToSettle {
			if j == 0 {
				if err := checkInAndValidateNewMailNoClear(kaijuArr[i], rtype, t); err != nil {
					t.Fatalf(color.Red("%d: %v"), i, err)
				}
			} else {
				if !hasRankingRewardMail(kaijuArr[i], rtype, t) {
					t.Fatalf(color.Red("%d: no ranking reward mail for %v"), i, rtype)
				}
			}
		}
		tryClearMailbox(kaijuArr[i])
	}
}

func testAfterRegister(t *testing.T, kaijuArr []*kaiju.FKaiju) {
	firstRtype := cms.ArenaRankingTypes[0]
	rankingPackRow := cms.RankingPackRowsByType[firstRtype]
	arenaPackRow := rankingPackRow.ArenaPackNoRow
	ticketItemRow := arenaPackRow.ContentTicketNoRow.TicketItemNoRow

	k := kaijuArr[0]
	waitDuration := gconf.ClusterRanking.RefreshInterval + time.Millisecond*100

	t.Logf("%v my user id: %v: sleeping %v to wait to refresh ranking", nowString(),
		k.UserId(), waitDuration)
	time.Sleep(waitDuration)

	myHero := k.GetHero()
	myArena := myHero.Pvp.Arena

	prevTicketCount := k.CountItem(ticketItemRow.No)
	if prevTicketCount < 3 {
		k.CheatItem(ticketItemRow.No, 3-prevTicketCount)
		prevTicketCount = k.CountItem(ticketItemRow.No)
		if prevTicketCount < 3 {
			t.Fatalf(color.Red("cannot cheat ticket item: %v"), k.GetLastErr())
		}
		t.Logf("%v cheated ticket item to have %d", nowString(), prevTicketCount)
	} else {
		t.Logf("%v already have %d ticket item", nowString(), prevTicketCount)
	}

	k.PvpArenaHome()
	if err := k.GetLastErr(); err != nil {
		t.Fatalf(color.Red("get arena home: %v"), err)
	}

	validateCombatRecord(t, k, firstRtype, 0, false)

	rankings := k.LastL2cPacket().(*l2c.FPvpArenaHome).Rankings
	if len(rankings) != 2 {
		t.Fatalf(color.Red("expected 2 rankings, got %d"), len(rankings))
	}
	for _, ranking := range rankings {
		if len(ranking.TopRanking) == 0 {
			t.Fatalf(color.Red("expected top rankings, got empty for %v"), ranking.RankingType)
		}
		if len(ranking.TopRanking) > cms.ArenaHomeMaxTopCount {
			t.Fatalf(color.Red("expected top rankings count <= %d, got %d for %v"),
				cms.ArenaHomeMaxTopCount, len(ranking.TopRanking), ranking.RankingType)
		}
	}

	myRank := rankings[0].MyRank

	t.Logf("%v my user id %v / rank %v / score %v", nowString(),
		myRank.UserId, myRank.Rank, myRank.Score)

	k.PvpArenaGetCandidates(firstRtype)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf(color.Red("get arena candidates: %v"), err)
	}

	logArenaCandidates(t, k)

	candidates := myArena.Candidates
	listRow := cms.FindArenaListRow(firstRtype, myRank.Score)
	if len(candidates) != int(listRow.Total) {
		t.Fatalf(color.Red("expected %d candidates, got %d for %v"),
			listRow.Total, len(candidates), firstRtype)
	}

	t.Logf("%v get candidates again", nowString())
	k.PvpArenaGetCandidates(firstRtype)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf(color.Red("get arena candidates 2: %v"), err)
	}

	logArenaCandidates(t, k)

	k.PvpArenaEnter(1)
	t.Logf("%v entering arena against %v", nowString(), myArena.OppId)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf(color.Red("enter arena: %v"), err)
	}

	enterPacket := k.LastL2cPacket().(*l2c.FPvpArenaEnter)
	if enterPacket.UserId != myArena.OppId {
		t.Fatalf(color.Red("expected user id %d, got %d"), myArena.OppId, enterPacket.UserId)
	}

	k.PvpArenaWin()
	arenaRecord := k.GetLastArenaRecord()
	t.Logf("%v result: %v", nowString(), arenaRecord)

	k.ContinueOnNoError(func() { k.PvpArenaHome() })

	validateCombatRecord(t, k, firstRtype, 1, true)

	k.ContinueOnNoError(func() { k.PvpArenaGetCandidates(firstRtype) })
	k.ContinueOnNoError(func() { k.PvpArenaEnter(2) })
	t.Logf("%v entering arena against %v", nowString(), myArena.OppId)
	k.ContinueOnNoError(func() { k.PvpArenaLose() })
	arenaRecord = k.GetLastArenaRecord()
	t.Logf("%v result:%v", nowString(), arenaRecord)

	if err := k.GetLastErr(); err != nil {
		t.Fatalf(color.Red("lose arena: %v"), err)
	}

	k.ContinueOnNoError(func() { k.PvpArenaHome() })

	validateCombatRecord(t, k, firstRtype, 2, false)

	k.ContinueOnNoError(func() { k.PvpArenaGetCandidates(firstRtype) })
	k.ContinueOnNoError(func() { k.PvpArenaEnter(3) })
	t.Logf("%v entering arena against %v", nowString(), myArena.OppId)
	k.ContinueOnNoError(func() { k.PvpArenaWin() })
	arenaRecord = k.GetLastArenaRecord()
	t.Logf("%v result:%v", nowString(), arenaRecord)

	k.ContinueOnNoError(func() { k.PvpArenaHome() })
	validateCombatRecord(t, k, firstRtype, 3, true)

	if err := k.GetLastErr(); err != nil {
		t.Fatalf(color.Red("win arena 2: %v"), err)
	}

	curTicketCount := k.CountItem(ticketItemRow.No)
	if prevTicketCount-curTicketCount != 3 {
		t.Fatalf(color.Red("ticket item count mismatch: %d - %d != 3"), prevTicketCount, curTicketCount)
	}

	t.Logf("%v my user id: %v: sleeping %v to wait to refresh ranking after combat", nowString(),
		k.UserId(), waitDuration)
	time.Sleep(waitDuration)

	validateArenaRank(t, k, cms.ArenaRankingTypes[0], 1)
	validateArenaRank(t, k, cms.ArenaRankingTypes[1], -1)
}

func prepareSettleArena(index int) (*kaiju.FKaiju, error) {
	k, err := prepareDevToPlay()
	if err != nil {
		return nil, err
	}

	girlCombatPower := float64(10000 + index)
	lordCombatPower := float64(20000 + index)

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.RankingUnlockRow) })
	k.ContinueOnNoError(func() { k.SocialRegisterRanking() })
	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.ArenaUnlockRow) })
	k.ContinueOnNoError(func() { k.PvpArenaRegister(girlCombatPower, lordCombatPower) })

	return k, tryClearMailbox(k)
}

func triggerSettleArenaAndValidateEnd(t *testing.T) error {
	settleKeys := make([]string, len(gArenaRankingTypesToSettle))
	for i, rtype := range gArenaRankingTypesToSettle {
		settleKeys[i] = wredis.MakeRankingSettleClusterKey(wredis.MakeClusterRankingName(rtype), 1)
	}

	// order matters
	world.IncResetCounter(cms.ResetContentArenaDaily)
	world.IncResetCounter(cms.ResetContentArenaWeekly)

	waitDuration := gconf.ClusterRanking.RefreshInterval + time.Millisecond*100
	t.Logf("%v sleeping %v to wait for settlement", nowString(), waitDuration)
	time.Sleep(waitDuration)

	for i := range gArenaRankingTypesToSettle {
		settleKey := settleKeys[i]
		redisRc, err := wredis.HGetInt(settleKey, wredis.GResetCounterField)
		resetCounter := world.ResetCounter(gArenaResetContentsToSettle[i])
		if redisRc != resetCounter || err != nil {
			return fmt.Errorf("reset counter mismatch: %v != %v error %v", redisRc, resetCounter, err)
		}
	}

	return nil
}

func checkInAndValidateNewMailNoClear(k *kaiju.FKaiju, rankingType cms.ERankingType,
	t *testing.T) error {

	k.ContinueOnNoError(func() { k.CheckInStatus() })
	k.ContinueOnNoError(func() { k.MailStatus() })
	if k.GetLastErr() != nil {
		return fmt.Errorf("check in and mail status: %v", k.GetLastErr())
	}

	status := k.GetLastCheckInStatus()
	if !status.RefreshMail {
		return fmt.Errorf("refresh mail should be true")
	}

	if !hasRankingRewardMail(k, rankingType, t) {
		return fmt.Errorf("no ranking reward mail")
	}

	return nil
}

func validateArenaRank(t *testing.T, k *kaiju.FKaiju, rtype cms.ERankingType,
	expectedRank int32) {

	k.SocialGetArenaRanking(rtype)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf(color.Red("get arena ranking: %v"), err)
	}

	ranking := k.LastL2cPacket().(*l2c.FSocialGetArenaRanking)

	myRank := &ranking.MyRank

	t.Logf("%v %v top %d my user id %v / rank %v / score %v", nowString(),
		rtype, len(ranking.TopRanking), myRank.UserId, myRank.Rank, myRank.Score)

	if expectedRank < 0 {
		return
	}

	if ranking.MyRank.Rank != expectedRank {
		t.Fatalf(color.Red("expected rank %d, got %d"), expectedRank, ranking.MyRank.Rank)
	}
}

func validateCombatRecord(t *testing.T, k *kaiju.FKaiju, rtype cms.ERankingType,
	combatCount int, isWin bool) {

	myArena := k.GetHero().Pvp.Arena

	if len(myArena.RankingRecords[rtype]) != combatCount {
		t.Fatalf(color.Red("expected %d ranking records, got %d"),
			combatCount, len(myArena.RankingRecords[rtype]))
	}

	if combatCount == 0 {
		return
	}

	record := &myArena.RankingRecords[rtype][combatCount-1]

	if record.IsWin != isWin {
		t.Fatalf(color.Red("expected win(%v) record, got win(%v)"),
			isWin, record.IsWin)
	}

	if time.Since(time.Unix(int64(record.Opponent.WinTimeUs), 0)) > time.Hour {
		t.Fatal(color.Red("expected opponent win time to be recent"))
	}
}

// call after candidates
func combatArena(t *testing.T, try *fKaijuCombatTry, kaijuArr []*kaiju.FKaiju) {
	k1 := kaijuArr[try.kaiju1]
	k2 := kaijuArr[try.kaiju2]

	k1Arena := k1.GetHero().Pvp.Arena

	index := -1
	for i := range k1Arena.Candidates {
		if k1Arena.Candidates[i].UserId == k2.UserId() {
			index = i
			break
		}
	}

	if index == -1 {
		t.Fatalf(color.Red("k%d cannot find k%d in candidates"), try.kaiju1, try.kaiju2)
	}

	k1.PvpArenaEnter(index)

	if try.isWin {
		k1.ContinueOnNoError(func() { k1.PvpArenaWin() })
	} else {
		k1.ContinueOnNoError(func() { k1.PvpArenaLose() })
	}

	k1.ContinueOnNoError(func() { k1.PvpArenaHome() })
	k1.ContinueOnNoError(func() { k1.PvpArenaGetCandidates(try.rtype) })

	t.Logf("%v get candidates", nowString())
	logArenaCandidates(t, k1)

	k1.ContinueOnNoError(func() { k1.PvpArenaGetCandidates(try.rtype) })

	t.Logf("%v get candidates again", nowString())
	logArenaCandidates(t, k1)

	if k1.GetLastErr() != nil {
		t.Fatalf(color.Red("k%d combat k%d: %v"), try.kaiju1, try.kaiju2, k1.GetLastErr())
	}
}

func onlyStartCombatArena(t *testing.T, try *fKaijuCombatTry, kaijuArr []*kaiju.FKaiju) {
	k1 := kaijuArr[try.kaiju1]
	k2 := kaijuArr[try.kaiju2]

	k1Arena := k1.GetHero().Pvp.Arena

	index := -1
	for i := range k1Arena.Candidates {
		if k1Arena.Candidates[i].UserId == k2.UserId() {
			index = i
			break
		}
	}

	if index == -1 {
		t.Fatalf(color.Red("k%d cannot find k%d in candidates"), try.kaiju1, try.kaiju2)
	}

	k1.PvpArenaEnter(index)

	if k1.GetLastErr() != nil {
		t.Fatalf(color.Red("k%d combat k%d: %v"), try.kaiju1, try.kaiju2, k1.GetLastErr())
	}
}

func logArenaCandidates(t *testing.T, k *kaiju.FKaiju) {
	myArena := k.GetHero().Pvp.Arena
	candidates := myArena.Candidates
	for _, c := range candidates {
		t.Logf("%v candi user id %v: rank %v: score %v", nowString(), c.UserId, c.Rank, c.Score)
	}
}

func logArenaRecords(k *kaiju.FKaiju, t *testing.T, rtype cms.ERankingType, expectedCount int) {
	myArena := k.GetHero().Pvp.Arena

	records := myArena.RankingRecords[rtype]

	t.Logf("%v arena records for user id %v type %v: %d",
		nowString(), k.UserId(), rtype, len(records))

	for _, record := range records {
		t.Logf("%v OppId %v win %v attacked %v oldScore %d newScore %d",
			nowString(), record.Opponent.UserId, record.IsWin, record.IsAttacked,
			record.MyScoreDiff.OldScore, record.MyScoreDiff.NewScore)
	}

	if len(records) != expectedCount {
		t.Fatalf(color.Red("expected %d arena records, got %d"),
			expectedCount, len(records))
	}
}

*/