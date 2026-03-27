package hunt

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package hunt

import (
	"fmt"
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/whunt"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmon"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleStatus(c *gin.Context) {
	s := session.Default(c)

	// spawn code requires hero and inven
	if s.Store().Hero == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoHero)
		return
	}
	if s.Store().Inven == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoInven)
		return
	}

	// no need to get empty JSON
	if s.Store().HuntContent.Hunt == nil {
		hunt, err := whunt.GetHunt(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		s.Store().HuntContent.Hunt = hunt
	}

	myHuntContent := s.Store().HuntContent
	myHunt := myHuntContent.Hunt

	if myHuntContent.TrainingInfo.Trainings == nil && wunlock.IsHuntTrainingUnlocked(s.Store()) {
		trainingInfo, err := wdb.LoadHuntTrainings(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		}
		myHuntContent.TrainingInfo = trainingInfo
	}

	////////////////////////////////
	// Case 0: No hunt exists

	if myHunt == nil || myHunt.CurrentStageRow == nil || myHunt.HuntConditionRow == nil {
		out := &l2c.FHuntStatus{
			HuntState:      cms.HuntStateReady,
			TrainingStatus: myHuntContent.TrainingInfo.ToProto(),
		}
		c.JSON(http.StatusOK, out)
		return
	}

	////////////////////////////////
	// Case 1: hunt exists
	if myHunt.CurrentStageTime.IsZero() {
		myHunt.CurrentStageTime = timeop.UnixSecNow()
	}

	if myHunt.AccRewards == nil {
		huntRewards, err := witem.LoadHuntRewards(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		}
		myHunt.AccRewards = huntRewards
	}

	// Check reset time
	if !isResetCounterEqual(myHunt.ResetCounter) {
		// 하루가 지났으면 사냥 재진입 가능하므로 이전 사냥을 끝내고 생성 가능 상태로 변경
		whunt.FinishHunt(s.UserId(), myHunt, cms.HuntStateReady)
	} else if myHunt.RemainTimeInSec == 0 {
		// 하루가 지나지 않았으면 사냥 종료상태로 변경
		whunt.FinishHunt(s.UserId(), myHunt, cms.HuntStateFinished)
		s.Store().PendingTrackDiffs = append(s.Store().PendingTrackDiffs,
			genv.FPendingTrackDiff{
				TrackingType: cms.TrackingTypeHuntComplete,
				Cond1:        0,
				Cond2:        0,
				Added:        1,
			})
	}

	out := &l2c.FHuntStatus{
		Area1No:         myHunt.Area1No,
		Area2No:         myHunt.Area2No,
		Area3No:         myHunt.Area3No,
		CurrentStageNo:  myHunt.CurrentStageRow.No,
		CurrentStageUs:  cms.FI64Id(myHunt.CurrentStageTime.Unix()),
		AccRewards:      myHunt.AccRewards.Items,
		HuntCondNo:      myHunt.HuntConditionRow.No,
		TotalStageCount: int32(myHunt.TotalStageCount),
		ResetCounter:    int32(myHunt.ResetCounter),
		RemainTimeSec:   myHunt.RemainTimeInSec,
		HuntState:       myHunt.HuntState,
		TrainingStatus:  myHuntContent.TrainingInfo.ToProto(),
	}

	// 보상이 캐시가 안되어 있는 경우 동일한 보상을 재 생성
	if len(myHunt.CurrentStageSpawns) == 0 {
		yard := wmon.SpawnForStageByHunt(myHunt, s.Store().Hero, s.Store().Inven)
		if yard.Err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, yard.Err)
			return
		}
		myHunt.CurrentStageSpawns = yard.SpawnWaves
	}
	if len(myHunt.CurrentStageSpawns) == 0 {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, fmt.Errorf("no spawn for hunt stage %d",
			myHunt.CurrentStageRow.No))
		return
	}
	out.SpawnWaves = myHunt.CurrentStageSpawns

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
		zapper.String("Trainings", myHuntContent.TrainingInfo.String()),
	)

	c.JSON(http.StatusOK, out)
}
*/
