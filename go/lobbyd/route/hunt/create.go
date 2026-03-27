package hunt

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package hunt

import (
	"errors"
	"fs1/cms"
	"fs1/common/random"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/whunt"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmon"
	"fs1/lobbyd/world/wtrack"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

var gErrNoAdv = errors.New("No adv is ready")

func handleCreate(c *gin.Context) {
	packet := &c2l.FHuntCreate{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	if ok := wunlock.IsHuntButtonUnlocked(s.Store()); !ok {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return
	}

	myInven := s.Store().Inven
	myAdv := s.Store().Adv

	myHunt := s.Store().HuntContent.Hunt
	// Load hunt into cache if not loaded
	if myHunt == nil {
		var err error
		if myHunt, err = whunt.GetHunt(s.UserId()); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
			return
		}
	}

	// Check previous hunt
	if myHunt != nil && isResetCounterEqual(myHunt.ResetCounter) {
		// 하루에 한번만 사냥할 수 있으므로 클라이언트 생성 패킷을 보내면 안됨
		switch myHunt.HuntState {
		case cms.HuntStateFinished:
			// 사냥이 종료된 경우
			rtutil.JsonSerr(c, serr.CodeHuntResetTime)
		case cms.HuntStateReady:
			// 사냥이 종료되고 하루가 지난걸로 설정된 경우 (발생할 수 없는 케이스이나 로직 오류 보정을 위해 추가)
			whunt.FinishHunt(s.UserId(), myHunt, cms.HuntStateFinished)
			rtutil.JsonSerr(c, serr.CodeInvalidState)
		default:
			// 완료 안된 사냥이 있을 경우
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
		}
		return
	}

	myHunt = genv.NewHunt()

	// HuntCondition is 0 based index
	huntCondNo := packet.HuntCondNo
	// Fetch HuntCond
	huntCondRow := cms.HuntCond[huntCondNo]
	if huntCondRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, gErrNoHuntCond)
		return
	}

	// Fetch first hunt stage
	areaNos := []cms.FAdvAreaNo{packet.Area1No, packet.Area2No, packet.Area3No}
	firstStageRow, err := getFristHuntStage(areaNos)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	if ok := checkAvailableAreas(myAdv.HighestStageNo, myAdv.HighestStageDiff, areaNos); !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	itemDiff := genv.NewItemDiff()
	if huntCondRow.ItemNo != cms.ItemNoInvalid && huntCondRow.Amount > 0 {
		ig := myInven.MapByItemNo[huntCondRow.ItemNo]
		if ig == nil {
			rtutil.JsonSerr(c, serr.CodeInsufficientHuntCost)
			return
		}
		if err := ig.CanDecAmount(int(huntCondRow.Amount)); err != nil {
			rtutil.JsonSerr(c, serr.CodeInsufficientHuntCost)
			return
		}
		witem.ConsumeStackItemToDiff(ig.ToStackItem(), int(huntCondRow.Amount), itemDiff)
		if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}
	}

	s.Store().HuntContent.Hunt = myHunt

	// TODO: Difficulty가 stage에 영향을 주는 기획이 나오면 이에 대한 구현 필요
	if s.Store().Adv != nil {
		myHunt.Difficulty = s.Store().Adv.Difficulty
	}

	stageRng := random.NewUnlocked()
	curTime := timeop.UnixSecNow()

	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)
	wtrack.AccumulateToDiff(s, cms.TrackingTypeHuntEnter, 1, 0, 0, trackDiff)

	resetCounter := world.ResetCounter(cms.ResetContentHunt)
	dbHunt := &wdb.FHuntToCreate{
		UserId:           s.UserId(),
		Area1No:          int32(packet.Area1No),
		Area2No:          int32(packet.Area2No),
		Area3No:          int32(packet.Area3No),
		HuntCondNo:       huntCondRow.No,
		ResetCounter:     int32(resetCounter),
		CurrentStageNo:   firstStageRow.No,
		CurrentStageSeed: stageRng.State(),
		RemainTimeInSec:  huntCondRow.LimitTime,
		TrackDiff:        trackDiff,
	}

	// Update the hunts DB record.
	err = wdb.CreateHunt(dbHunt)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}
	// Update the items DB record
	if err := wdb.SaveInventory(s.UserId(), itemDiff); err != nil {
		rtutil.JsonSerr(c, serr.CodeInsufficientHuntCost)
		return
	}
	// Apply to inventory
	witem.ApplyToInventory(s, itemDiff)
	wtrack.ApplyTrackDiff(s, trackDiff)

	myHunt.Area1No = cms.FAdvAreaNo(dbHunt.Area1No)
	myHunt.Area2No = cms.FAdvAreaNo(dbHunt.Area2No)
	myHunt.Area3No = cms.FAdvAreaNo(dbHunt.Area3No)
	myHunt.HuntConditionRow = huntCondRow
	myHunt.CurrentStageRow = firstStageRow
	myHunt.CurrentStageTime = curTime
	myHunt.CurrentStageRng = stageRng
	myHunt.ResetCounter = int(dbHunt.ResetCounter)
	myHunt.RemainTimeInSec = huntCondRow.LimitTime
	myHunt.HuntState = cms.HuntStatePlaying

	yard := wmon.SpawnForStageByHunt(myHunt, s.Store().Hero, s.Store().Inven)
	if yard.Err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, yard.Err)
		return
	}
	myHunt.CurrentStageSpawns = yard.SpawnWaves

	out := &l2c.FHuntCreate{
		ResetCounter:  int32(myHunt.ResetCounter),
		StageNo:       myHunt.CurrentStageRow.No,
		SpawnWaves:    yard.SpawnWaves,
		Items:         witem.ItemDiffToProtoItems(s, itemDiff),
		RemainTimeSec: myHunt.RemainTimeInSec,
		HuntState:     myHunt.HuntState,
		TrackDiff:     genv.ToProtoTrackDiff(trackDiff),
	}

	rtutil.Log(c,
		zapper.Int("Area1No", int(myHunt.Area1No)),
		zapper.Int("Area2No", int(myHunt.Area2No)),
		zapper.Int("Area3No", int(myHunt.Area3No)),
		zapper.Int("CurrentStageNo", int(myHunt.CurrentStageRow.No)),
		zapper.Int("HuntCondNo", int(myHunt.HuntConditionRow.No)),
		zapper.Int("TotalStageCount", int(myHunt.TotalStageCount)),
		zapper.Int("ResetCounter", int(myHunt.ResetCounter)),
		zapper.Int("RemainTimeSec", int(myHunt.RemainTimeInSec)),
		zapper.String("HuntState", myHunt.HuntState.String()),
	)

	c.JSON(http.StatusOK, out)
}
*/
