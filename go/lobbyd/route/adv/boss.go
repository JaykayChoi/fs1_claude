package adv

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/random"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmon"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleEncounterAreaBoss(c *gin.Context) {
	packet := &c2l.FAdvEncounterAreaBoss{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateAdvInProgress(c, packet.AdvType, packet.StageNo)
	if s == nil {
		return
	}

	myAdv := world.GetCommonByAdvType(packet.AdvType, s.Store())

	rtutil.Log(c,
		zapper.String("AdvType", packet.AdvType.String()),
		zapper.Int("StageNo", int(packet.StageNo)),
		zapper.Int("WaveNo", int(packet.WaveNo)))

	wave := cms.GetAreaBossWaveOfStage(myAdv.CurrentStageRow)
	if wave == nil || wave.No != packet.WaveNo {
		err := fmt.Errorf("%w: stage %d wave %d", gErrNoAreaBoss, packet.StageNo, packet.WaveNo)
		zapper.Error("Invalid packet sequence: expected [Challenge → Encounter → Lose], but received [Challenge → Lose → Encounter]", err)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
		return
	}

	if myAdv.AreaFlag&genv.AreaFlagEncounterBoss != 0 {
		// already encountered
		// actually, client need not send this packet
		out := &l2c.FAdvEncounterAreaBoss{
			AdvType:     packet.AdvType,
			IsNew:       false,
			EncounterUs: cms.FI64Id(myAdv.AreaBossEncounterTime.Unix()),
			AreaFlag:    int8(myAdv.AreaFlag),
		}
		c.JSON(http.StatusOK, out)
		return
	}

	dbAdv := &wdb.FAdvToEncounterAreaBoss{
		UserId:        s.UserId(),
		AreaFlag:      myAdv.AreaFlag | genv.AreaFlagEncounterBoss,
		EncounterTime: timeop.UnixSecNow(),
		AdvType:       packet.AdvType,
	}

	if err := wdb.EncounterAreaBoss(dbAdv); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	myAdv.AreaFlag = dbAdv.AreaFlag
	myAdv.AreaBossEncounterTime = dbAdv.EncounterTime

	out := &l2c.FAdvEncounterAreaBoss{
		AdvType:     packet.AdvType,
		IsNew:       true,
		EncounterUs: cms.FI64Id(myAdv.AreaBossEncounterTime.Unix()),
		AreaFlag:    int8(myAdv.AreaFlag),
	}
	c.JSON(http.StatusOK, out)
}

func handleChallengeAreaBoss(c *gin.Context) {
	packet := &c2l.FAdvChallengeAreaBoss{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateAdvInProgress(c, packet.AdvType, packet.StageNo)
	if s == nil {
		return
	}

	myAdv := world.GetCommonByAdvType(packet.AdvType, s.Store())

	rtutil.Log(c,
		zapper.String("AdvType", packet.AdvType.String()),
		zapper.Int("StageNo", int(packet.StageNo)),
		zapper.Int("WaveNo", int(packet.WaveNo)))

	if myAdv.AreaFlag&genv.AreaFlagEncounterBoss == 0 {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoEncounterAreaBoss)
		return
	}

	wave := getAreaBossWaveOfArea(myAdv.CurrentStageRow)
	if wave == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoAreaBoss)
		return
	}

	if myAdv.CurrentStageRow.No == wave.AdvStageNo {
		// already here, ignore
		rtutil.JsonSerrWithError(c, serr.CodeAlreadyInStage, gErrNoAreaBoss)
		return
	}

	yard := &fMoveStageYard{
		next:       wave.AdvStageNoRow,
		difficulty: myAdv.Difficulty,
		c:          c,
		s:          s,
		myAdv:      myAdv,
		advType:    packet.AdvType,
	}

	// error response is done in the function
	if err := moveToStageWithoutReward(yard); err != nil {
		return
	}

	out := &l2c.FAdvChallengeAreaBoss{
		AdvType:    packet.AdvType,
		StageNo:    myAdv.CurrentStageRow.No,
		StageUs:    cms.FI64Id(myAdv.CurrentStageTime.Unix()),
		SpawnWaves: yard.sYard.SpawnWaves,
		AreaFlag:   int8(myAdv.AreaFlag),
	}

	c.JSON(http.StatusOK, out)
}

func handleSummonAreaBoss(c *gin.Context) {
	packet := &c2l.FAdvSummonAreaBoss{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if packet.RepeatCount < 1 {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	dropMult := num.Max(int(packet.DropMult), 1)

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	if !wunlock.IsAreaBossUnlocked(s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return
	}

	rtutil.Log(c,
		zapper.Int("MonSpawnNo", int(packet.MonSpawnNo)),
		zapper.Int("RepeatCount", int(packet.RepeatCount)),
		zapper.Int("DropMult", int(packet.DropMult)))

	myAdv := s.Store().Adv
	myInven := s.Store().Inven

	cost := int(cms.BossSummonCost * packet.RepeatCount * packet.DropMult)

	if witem.CountByNo(myInven, cms.ItemNoMonCore) < cost {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return
	}

	boss, ok := cms.AreaBossMap[packet.MonSpawnNo]
	if !ok {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNotAreaBoss)
		return
	}

	if !canGoToStageOfWave(boss.Wave, myAdv) {
		rtutil.JsonSerrWithError(c, serr.CodeUnreachableAdvStage, gErrNotAreaBoss)
		return
	}

	if !wmon.IsFound(boss.Spawn.MonNoRow, myAdv.FoundMonMap, myInven.MapByMonToFindNo) {
		rtutil.JsonSerr(c, serr.CodeUnfoundMonster)
		return
	}

	stageRng := random.NewUnlocked()

	dbBoss := &wdb.FAreaBossToSummon{
		UserId:      s.UserId(),
		StageNo:     boss.Wave.AdvStageNo,
		StageTime:   timeop.UnixSecNow(),
		StageSeed:   stageRng.State(),
		RepeatCount: int(packet.RepeatCount),
		DropMult:    dropMult,
	}

	err := wdb.SummonAreaBoss(dbBoss)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	myAdv.SummonStageRow = boss.Wave.AdvStageNoRow
	myAdv.SummonStageTime = dbBoss.StageTime
	myAdv.SummonStageRng = stageRng
	myAdv.SummonRepeatCount = dbBoss.RepeatCount
	myAdv.SummonDropMult = dbBoss.DropMult

	yard := wmon.SpawnForStageBySummon(myAdv, s.Store().User, s.Store().Inven)
	if yard.Err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, yard.Err)
		return
	}

	myAdv.SummonStageSpawns = yard.SpawnWaves

	out := &l2c.FAdvSummonAreaBoss{
		StageNo:     myAdv.SummonStageRow.No,
		StageUs:     cms.FI64Id(myAdv.SummonStageTime.Unix()),
		SpawnWaves:  yard.SpawnWaves,
		RepeatCount: int32(myAdv.SummonRepeatCount),
		DropMult:    int32(myAdv.SummonDropMult),
	}

	c.JSON(http.StatusOK, out)
}

func handleWinAreaBoss(c *gin.Context) {
	packet := &c2l.FAdvWinAreaBoss{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateSummonInProgress(c, packet.StageNo)
	if s == nil {
		return
	}

	myAdv := s.Store().Adv
	myInven := s.Store().Inven
	cost := int(cms.BossSummonCost) * myAdv.SummonDropMult
	consumeItem := witem.GetStackable(myInven, cms.ItemNoMonCore)

	rtutil.Log(c, zapper.Int("SummonStageNo", int(packet.StageNo)))

	if err := world.ValidateWaveRecord(myAdv.SummonStageSpawns, packet.WaveRecords); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if cost > 0 {
		if err := consumeItem.CanDecAmount(cost); err != nil {
			// weird case
			rtutil.JsonSerrWithError(c, serr.CodeInsufficientItem, err)
			return
		}
	}

	repeatCount := myAdv.SummonRepeatCount - 1
	stay := packet.Stay
	if repeatCount == 0 {
		stay = false
	} else if stay && cost > 0 && consumeItem.CanDecAmount(cost*2) != nil {
		stay = false
		repeatCount = 0
	}
	rtutil.Log(c, zapper.Bool("Stay", stay), zapper.Int("RepeatCount", int(repeatCount)))

	killed := world.ProcKill(s, cms.QuestDomainAdv, myAdv.SummonStageSpawns, packet.WaveRecords, myAdv.SummonStageRng)

	if cost > 0 {
		witem.ConsumeStackItemToDiff(consumeItem, cost, killed.ItemDiff)
		if err := witem.ValidateDiff(c, s, killed.ItemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}
	}

	out := &l2c.FAdvWinAreaBoss{
		DropMult: int32(myAdv.SummonDropMult),
	}

	if stay {
		nextStage := myAdv.SummonStageRow
		dbBoss := &wdb.FAreaBossToWinToStay{
			UserId:      s.UserId(),
			StageNo:     nextStage.No,
			StageTime:   timeop.UnixSecNow(),
			StageSeed:   myAdv.SummonStageRng.State(),
			MonKillInfo: killed,
		}
		if err := wdb.WinAreaBossToStay(dbBoss); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myAdv.SummonRepeatCount = repeatCount
		myAdv.SummonStageRow = nextStage
		myAdv.SummonStageTime = dbBoss.StageTime

		yard := wmon.SpawnForStageBySummon(myAdv, s.Store().User, s.Store().Inven)
		if yard.Err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, yard.Err)
			return
		}
		myAdv.SummonStageSpawns = yard.SpawnWaves

		out.StageNo = myAdv.SummonStageRow.No
		out.StageUs = cms.FI64Id(myAdv.SummonStageTime.Unix())
		out.SpawnWaves = yard.SpawnWaves
		out.RepeatCount = int32(myAdv.SummonRepeatCount)
	} else {
		dbBoss := &wdb.FAreaBossToWinToLeave{
			UserId:      s.UserId(),
			MonKillInfo: killed,
		}
		if err := wdb.WinAreaBossToLeave(dbBoss); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}

		clearSummonStage(myAdv)

		// zero values are used for other fields
		out.StageUs = cms.FI64Id(cms.DateTimeZeroUs)
		out.SpawnWaves = []co.FSpawnWave{}
	}

	world.ApplyKilledToStore(s, killed)

	foundMonsters := wmon.ProcFind(myAdv.FoundMonMap, killed.KilledMonsters)
	out.FoundMonsters = sliceToProtoFoundMonsters(foundMonsters)

	world.MakeReward(s, killed, &out.Reward)
	out.TrackDiff = genv.ToProtoTrackDiff(killed.TrackDiff)

	c.JSON(http.StatusOK, out)
}

func handleLoseAreaBoss(c *gin.Context) {
	packet := &c2l.FAdvLoseAreaBoss{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateSummonInProgress(c, packet.StageNo)
	if s == nil {
		return
	}

	myAdv := s.Store().Adv

	err := wdb.LoseAreaBoss(s.UserId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	clearSummonStage(myAdv)

	rtutil.Log(c, zapper.Bool("IsCanceled", packet.IsCanceled))

	out := &l2c.FAdvLoseAreaBoss{}

	c.JSON(http.StatusOK, out)
}

func canGoToStageOfWave(wave *cms.FAdvWaveRow, myAdv *genv.FAdv) bool {
	return cms.CanGoToStageOfWave(wave, myAdv.HighestStageDiff, myAdv.HighestStageNo)
}

func validateSummonInProgress(c *gin.Context, cliStageNo cms.FAdvStageNo) *session.FSession {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	myAdv := s.Store().Adv

	if myAdv.SummonStageRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, gErrNoStart)
		return nil
	}

	srvStageNo := myAdv.SummonStageRow.No
	if cliStageNo != srvStageNo {
		err := fmt.Errorf("%w: client %d server %d", gErrStageMismatch, cliStageNo, srvStageNo)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return nil
	}

	return s
}

func clearSummonStage(myAdv *genv.FAdv) {
	myAdv.SummonStageRow = nil
	myAdv.SummonStageTime = time.Time{}
	myAdv.SummonStageRng = nil
	myAdv.SummonStageSpawns = nil
	myAdv.SummonRepeatCount = 0
	myAdv.SummonDropMult = 1
}
*/
