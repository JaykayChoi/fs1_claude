package hunt

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package hunt

import (
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/whunt"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/co"
	"fs1/serr"
	"slices"

	"github.com/gin-gonic/gin"
)

var gErrEmptyHuntAreaAtSlot = errors.New("Empty hunting area at slot")
var gErrNoHuntCond = errors.New("No hunting condition is set")
var gErrNoHuntStage = errors.New("No hunting stage in the area")
var gErrStageMismatch = errors.New("unexpected stage no")

func Route(secure *gin.RouterGroup) {
	secure.POST("/hunt/status", handleStatus)
	secure.POST("/hunt/create", handleCreate)
	secure.POST("/hunt/change", handleChange)
	secure.POST("/hunt/win", handleWin)
	secure.POST("/hunt/lose", handleLose)
	secure.POST("/hunt/pause", handlePause)
	secure.POST("/hunt/resume", handleResume)
	secure.POST("/hunt/train", handleTraining)
}

func PauseHuntBySystem(s genv.ISession, myHunt *genv.FHunt) {
	if myHunt == nil {
		return
	}
	if myHunt.HuntState != cms.HuntStatePlaying {
		return
	}

	// remainTime := calRemainTimeInSec(myHunt, s)
	// myHunt.RemainTimeInSec = remainTime
	remainTime := myHunt.RemainTimeInSec

	onCRT := isResetCounterEqual(myHunt.ResetCounter)

	if !onCRT {
		whunt.FinishHunt(s.UserId(), myHunt, cms.HuntStateReady)
	} else if remainTime == 0 {
		whunt.FinishHunt(s.UserId(), myHunt, cms.HuntStateFinished)

		trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)
		wtrack.AccumulateToDiff(s, cms.TrackingTypeHuntComplete, 1, 0, 0, trackDiff)
		wdb.SaveTrackDiff(s.UserId(), trackDiff)
	} else {
		myHunt.HuntState = cms.HuntStatePaused
		wdb.PauseHunt(s.UserId(), remainTime, myHunt.HuntState)
	}
}

func getFristHuntStage(areaNos []cms.FAdvAreaNo) (*cms.FAdvStageRow, error) {
	for i := 0; i < len(areaNos); i++ {
		areaRow := cms.AdvArea[areaNos[i]]
		if areaRow == nil {
			continue
		}
		for _, stage := range areaRow.AdvStageNoRows {
			if stage.UseHunt {
				return stage, nil
			}
		}
	}
	return nil, gErrEmptyHuntAreaAtSlot
}

func getNextHuntStage(curStage *cms.FAdvStageRow, areaNos []cms.FAdvAreaNo) (*cms.FAdvStageRow, error) {
	// 1. Find the next stage in the current area
	curArea := curStage.AdvAreaNoRow
	stageIndex := int(curStage.StageIndex)

	// Search for a new stage in the current area
	for i := stageIndex + 1; i < len(curArea.AdvStageNoRows); i++ {
		nextStage := curArea.AdvStageNoRows[i]
		if nextStage.UseHunt {
			return nextStage, nil
		}
	}

	// 2. Find the next stage from the next area (wrap allowed)
	areaCnt := len(areaNos)
	candAreaNos := make([]cms.FAdvAreaNo, areaCnt)
	curAreaSlot := slices.Index(areaNos, curArea.No)
	for i := 0; i < areaCnt; i++ {
		nextAreaSlot := (curAreaSlot + 1 + i) % areaCnt
		candAreaNos[i] = areaNos[nextAreaSlot]
	}
	nextStage, err := getFristHuntStage(candAreaNos)
	if err != nil {
		return nil, err
	} else {
		return nextStage, nil
	}
}

func validateHuntInProgress(c *gin.Context, cliStageNo cms.FAdvStageNo) *session.FSession {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	myHunt := s.Store().HuntContent.Hunt
	if myHunt == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoHunt)
		return nil
	}

	if myHunt.CurrentStageRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, gErrNoStart)
		return nil
	}

	if myHunt.HuntConditionRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, gErrNoHuntCond)
		return nil
	}

	srvStageNo := myHunt.CurrentStageRow.No
	if cliStageNo != srvStageNo {
		err := fmt.Errorf("%w: client %d server %d", gErrStageMismatch, cliStageNo, srvStageNo)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return nil
	}

	return s
}

func checkExpired(myHunt *genv.FHunt, s genv.ISession) (int32, serr.ECodeType) {
	if myHunt.TotalStageCount >= int(myHunt.HuntConditionRow.LimitStageCount) {
		return 0, serr.CodeHuntMaxCount
	}

	if remainTime := calRemainTimeInSec(myHunt, s); remainTime > 0 {
		return remainTime, serr.CodeNoError
	}
	return 0, serr.CodeHuntTimeout
}

func calRemainTimeInSec(myHunt *genv.FHunt, s genv.ISession) int32 {
	if myHunt.RemainTimeInSec > myHunt.HuntConditionRow.LimitTime {
		zapper.Error("[panic?] hunt remain time is greater than the hunt LimitTime.", "UserId", s.NumUserId(),
			"RemainTimeInSec", myHunt.RemainTimeInSec, "LimitTime", myHunt.HuntConditionRow.LimitTime)
	}
	elapsedTimeInSec := int32(timeop.UnixSecElapsed(myHunt.CurrentStageTime))
	if elapsedTimeInSec < 0 {
		zapper.Error("[panic?] current time is less than the hunt CurrentStageTime.", "UserId", s.NumUserId(),
			"CurrentStageTime", myHunt.CurrentStageTime, "ElapsedTimeInSec", elapsedTimeInSec)
		elapsedTimeInSec = 0
	}
	remainTimeInSec := myHunt.RemainTimeInSec - elapsedTimeInSec
	if remainTimeInSec < 0 {
		remainTimeInSec = 0
	}
	if remainTimeInSec > myHunt.HuntConditionRow.LimitTime {
		zapper.Error("[panic?]hunt remain time is greater than the hunt LimitTime.", "UserId", s.NumUserId(),
			"RemainTimeInSec", remainTimeInSec, "LimitTime", myHunt.HuntConditionRow.LimitTime)
	}
	return int32(remainTimeInSec)
}

func isResetCounterEqual(resetCounter int) bool {
	refHuntResetCnt := world.ResetCounter(cms.ResetContentHunt)

	return resetCounter == refHuntResetCnt
}

func applyToHuntRewards(myHunt *genv.FHunt, actions []genv.IItemAction) {
	if myHunt == nil {
		return
	}

	rewards := myHunt.AccRewards
	if rewards == nil {
		return
	}

	for _, action := range actions {
		switch action.Type() {
		case genv.ItemActionTypeIncStack:
			item := witem.FindItemByNo(rewards.Items, action.No())
			ia := action.(*genv.FItemActionIncStack)
			if item != nil {
				item.Amount += cms.FI64Id(ia.GetAmount())
				continue
			}
			rewards.Items = append(rewards.Items, co.FItem{
				Id:     ia.Id,
				No:     ia.No(),
				Amount: cms.FI64Id(ia.Amount),
			})
		case genv.ItemActionTypeIncUnique:
			ia := action.(*genv.FItemActionIncUnique)
			for _, entry := range ia.Entries {
				rewards.Items = append(rewards.Items, co.FItem{
					Id:     entry.Id,
					No:     ia.No(),
					Amount: 1,
					Lv:     int32(entry.Lv),
					Opt:    entry.OptStr,
				})
			}
		}
	}
}

func checkAvailableAreas(highestStageNo cms.FAdvStageNo, highestDifficulty int, areaNos []cms.FAdvAreaNo) bool {
	for _, areaNo := range areaNos {
		if areaNo == cms.AdvAreaNoInvalid {
			continue
		}
		areaRow := cms.AdvArea[areaNo]
		if areaRow == nil {
			return false
		}
		if highestDifficulty > int(areaRow.OpenDifficulty) {
			continue
		}
		if highestDifficulty < int(areaRow.OpenDifficulty) {
			return false
		}
		stageLen := len(areaRow.AdvStageNoRows)
		if stageLen < 1 {
			return false
		}
		if highestStageNo < areaRow.AdvStageNoRows[stageLen-1].No {
			return false
		}
	}
	return true
}
*/
