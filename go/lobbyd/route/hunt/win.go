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
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wmon"
	"fs1/lobbyd/world/wpvp"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

var gErrNoStart = errors.New("/hunt/start first")

func handleWin(c *gin.Context) {
	packet := &c2l.FHuntWin{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateHuntInProgress(c, packet.StageNo)
	if s == nil {
		return
	}

	myAdv := s.Store().Adv
	myHunt := s.Store().HuntContent.Hunt

	if myHunt.HuntState != cms.HuntStatePlaying {
		err := fmt.Errorf("Hunt is not in progress.")
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if err := world.ValidateWaveRecord(myHunt.CurrentStageSpawns, packet.WaveRecords); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// Check timeout
	remainTimeInSec, errCode := checkExpired(myHunt, s)
	// 사냥 시간이 종료되어도 진행하고 있던 사냥까지는 승리/실패를 허용한다.
	if errCode != serr.CodeNoError && errCode != serr.CodeHuntTimeout {
		rtutil.JsonSerr(c, errCode)
		return
	}

	areaNos := []cms.FAdvAreaNo{myHunt.Area1No, myHunt.Area2No, myHunt.Area3No}
	curStage := myHunt.CurrentStageRow
	nextStage, err := getNextHuntStage(curStage, areaNos)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	if ok := checkAvailableAreas(myAdv.HighestStageNo, myAdv.HighestStageDiff, areaNos); !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	var huntState cms.EHuntState
	if packet.Finish == true || remainTimeInSec == 0 {
		if isResetCounterEqual(myHunt.ResetCounter) {
			huntState = cms.HuntStateFinished
		} else {
			huntState = cms.HuntStateReady
		}
	} else {
		huntState = cms.HuntStatePlaying
	}

	killed := world.ProcKill(s, cms.QuestDomainHunt, myHunt.CurrentStageSpawns, packet.WaveRecords, myHunt.CurrentStageRng)
	killed.IsHunt = true

	if huntState == cms.HuntStateFinished {
		wtrack.AccumulateToDiff(s, cms.TrackingTypeHuntComplete, 1, 0, 0, killed.TrackDiff)
	}

	dbHunt := &wdb.FHuntToWin{
		UserId:           s.UserId(),
		CurrentStageNo:   nextStage.No,
		CurrentStageSeed: myHunt.CurrentStageRng.State(),
		TotalStageCount:  int32(myHunt.TotalStageCount) + 1,
		RemainTimeInSec:  remainTimeInSec,
		HuntState:        huntState,
		MonKillInfo:      killed,
	}

	if err := wdb.WinHunt(dbHunt); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	wpvp.SaveClientCombatPower(s, packet.GirlCombatPower, packet.LordCombatPower)

	// Update inventory after DB write
	world.ApplyKilledToStore(s, killed)
	applyToHuntRewards(myHunt, killed.ItemDiff.Actions)

	// Update Hunt data after DB write
	myHunt.CurrentStageRow = nextStage
	myHunt.CurrentStageTime = timeop.UnixSecNow()
	myHunt.TotalStageCount = int(dbHunt.TotalStageCount)
	myHunt.RemainTimeInSec = remainTimeInSec
	myHunt.HuntState = dbHunt.HuntState

	// Fetch new monster spawners
	yard := wmon.SpawnForStageByHunt(myHunt, s.Store().User, s.Store().Inven)
	if yard.Err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, yard.Err)
		return
	}
	myHunt.CurrentStageSpawns = yard.SpawnWaves

	out := &l2c.FHuntWin{
		StageNo:       myHunt.CurrentStageRow.No,
		StageUs:       cms.FI64Id(myHunt.CurrentStageTime.Unix()),
		SpawnWaves:    yard.SpawnWaves,
		RemainTimeSec: remainTimeInSec,
		HuntState:     myHunt.HuntState,
		TrackDiff:     genv.ToProtoTrackDiff(killed.TrackDiff),
	}
	world.MakeReward(s, killed, &out.Reward)

	rtutil.Log(c,
		zapper.Int("CurrentStageNo", int(myHunt.CurrentStageRow.No)),
		zapper.Int("RemainTimeSec", int(myHunt.RemainTimeInSec)),
		zapper.String("HuntState", myHunt.HuntState.String()),
		s.Store().User.ClientCombatPowerLogField(),
	)

	c.JSON(http.StatusOK, out)
}
*/
