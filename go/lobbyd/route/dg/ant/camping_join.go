package dg_ant

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/random"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleJoinCamping(c *gin.Context) {
	packet := &c2l.FDgJoinAntCamping{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// 주석을 풀고 cms 데이터를 넣으면 다른 개미굴에서도 캠핑 가능하게 확장할 수 있다.
	if packet.AntPackNo != cms.CampingAntPackNo {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	antPackNo := packet.AntPackNo
	if !isCampingAllowed(antPackNo, packet.Slot) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s, ant := validateAntProgress(c, antPackNo)
	if s == nil {
		return
	}
	myInven := s.Store().Inven
	myDungeon := s.Store().Dungeon

	myMate := myInven.MapByMateNo[packet.MateNo]
	if myMate == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrNoMate)
		return
	}

	for _, cand := range ant.Campers {
		if cand.Mate.No == packet.MateNo {
			err := fmt.Errorf("mate is already camping: %d", cand.Mate.No)
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
			return
		}
	}

	remainSec, err := checkRecoveryTime(myDungeon.CampingRecoveryInfos, packet.MateNo)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
		return
	}
	if remainSec > 0 {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, fmt.Errorf("wait more: %d", remainSec))
		return
	}

	curTime := time.Now()
	dbCamper := wdb.FDgCamperToUpsert{
		Slot:          packet.Slot,
		Mate:          myMate,
		RewardRngSeed: random.NewUnlocked().State(),
		TrackDiff:     genv.NewTrackDiff(s, cms.QuestDomainGlobal),
	}

	wtrack.AccumulateToDiff(s, cms.TrackingTypeDgAntCamping, 1, 0, 0, dbCamper.TrackDiff)

	if err := wdb.JoinDgAntCamping(s.UserId(), antPackNo, dbCamper); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	myMate.IsLoaded = true
	camper := genv.NewCamper(dbCamper.Slot, dbCamper.Mate)
	camper.StartedTime = curTime
	ant.Campers[dbCamper.Slot] = camper

	recoveryInfo := myDungeon.CampingRecoveryInfos[myMate.No]
	if recoveryInfo == nil {
		myDungeon.CampingRecoveryInfos[myMate.No] = &genv.FCampingRecoveryInfo{StartedTime: time.Now()}
		recoveryInfo = myDungeon.CampingRecoveryInfos[myMate.No]
	}
	recoveryInfo.StartedTime = time.Now()

	wtrack.ApplyTrackDiff(s, dbCamper.TrackDiff)

	// zapper.Warn("Join camping", "mate.no", camper.Mate.No,
	// 	"StartedTime", recoveryInfo.StartedTime.String(), "FinishedTime", recoveryInfo.FinishedTime.String())

	out := &l2c.FDgJoinAntCamping{
		AntCamper: co.FDgAntCamper{
			AntPackNo: antPackNo,
			Camper:    camper.ToProto(),
		},
		TrackDiff: genv.ToProtoTrackDiff(dbCamper.TrackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func isValidAnt04CampingSlot(slot int32) bool {
	return slot >= 0 && slot < cms.DgAnt04CampingMaxMateSlot
}

func checkRecoveryTime(campRecoveryInfos genv.FDgCampingRecoveryInfos, mateNo cms.FMateNo) (int32, error) {
	recoveryInfo, ok := campRecoveryInfos[mateNo]
	if !ok {
		return 0, nil
	}

	remainSec, err := calculateRemainingSecondsToJoin(recoveryInfo.StartedTime, recoveryInfo.FinishedTime)
	return int32(remainSec), err
}

func calculateRemainingSecondsToJoin(startedTime time.Time, finishedTime time.Time) (int64, error) {
	if startedTime.IsZero() {
		return 0, nil
	}

	if finishedTime.IsZero() || finishedTime.Before(startedTime) {
		return int64(DgAnt04CampingMaxSec), fmt.Errorf("non idle camper")
	}

	engagedIntervalSec := min(timeop.UnixSecInterval(finishedTime, startedTime), int64(DgAnt04CampingMaxSec))
	reqIntervalSec := num.Max(engagedIntervalSec/int64(cms.MateCampingRecoveryFactor), int64(cms.MateCampingMinRecoverySec))
	calIntervalSec := timeop.UnixSecElapsed(finishedTime)
	remainSec := num.Max(reqIntervalSec-calIntervalSec, 0)

	return remainSec, nil
}
*/
