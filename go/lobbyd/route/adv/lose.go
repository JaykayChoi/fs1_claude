package adv

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wpvp"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleLose(c *gin.Context) {
	packet := &c2l.FAdvLose{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateAdvInProgress(c, packet.AdvType, packet.StageNo)
	if s == nil {
		return
	}

	myAdv := world.GetCommonByAdvType(packet.AdvType, s.Store())
	nextStage, nextDifficulty := determinNextStageOnLose(myAdv, packet.AdvType, packet.RepeatArea)

	yard := &fMoveStageYard{
		next:       nextStage,
		difficulty: nextDifficulty,
		c:          c,
		s:          s,
		myAdv:      myAdv,
		advType:    packet.AdvType,
	}

	// error response is done in the function
	if err := moveToStageWithoutReward(yard); err != nil {
		return
	}

	wpvp.SaveClientCombatPower(s, packet.GirlCombatPower, packet.LordCombatPower)

	rtutil.Log(c,
		zapper.String("AdvType", packet.AdvType.String()),
		zapper.Int("StageNo", int(packet.StageNo)),
		zapper.Int("WaveNo", int(packet.WaveNo)),
		zapper.Int("NextDifficulty", nextDifficulty),
		zapper.Int("NextStageNo", int(nextStage.No)),
		s.Store().User.ClientCombatPowerLogField(),
	)

	out := &l2c.FAdvLose{
		AdvType:    packet.AdvType,
		StageNo:    myAdv.CurrentStageRow.No,
		StageUs:    cms.FI64Id(myAdv.CurrentStageTime.Unix()),
		SpawnWaves: yard.sYard.SpawnWaves,
		AreaFlag:   int8(myAdv.AreaFlag),
		Difficulty: int32(myAdv.Difficulty),
	}

	c.JSON(http.StatusOK, out)
}

func handleMoveTo(c *gin.Context) {
	packet := &c2l.FAdvMoveTo{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateAdvInStart(c, packet.AdvType)
	if s == nil {
		return
	}

	myAdv := world.GetCommonByAdvType(packet.AdvType, s.Store())

	nextDifficulty := int(packet.Difficulty)
	nextStage := cms.AdvStage[packet.StageNo]

	if nextStage == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, gErrNoStage)
		return
	}

	nextHighDiff := myAdv.HighestStageDiff
	nextHighStageNo := myAdv.HighestStageNo
	highStage := cms.AdvStage[myAdv.HighestStageNo]
	if highStage != nil {
		nextHighStage, wrap := cms.GetNextStage(highStage, myAdv.HighestStageDiff)
		nextHighStageNo = nextHighStage.No
		if wrap {
			nextHighDiff += 1
		}

		if packet.GoToLast {
			nextStage = nextHighStage
			nextDifficulty = nextHighDiff
		}
	}

	if ok := cms.CanGoToStageOfDifficulty(nextDifficulty, nextStage.No,
		nextHighDiff, nextHighStageNo); !ok {
		rtutil.JsonSerr(c, serr.CodeUnreachableAdvStage)
		return
	}

	yard := &fMoveStageYard{
		next:       nextStage,
		difficulty: nextDifficulty,
		c:          c,
		s:          s,
		myAdv:      myAdv,
		advType:    packet.AdvType,
	}

	// error response is done in the function
	if err := moveToStageWithoutReward(yard); err != nil {
		return
	}

	myAdv.AreaFlag = 0

	rtutil.Log(c,
		zapper.Int("NextDifficulty", myAdv.Difficulty),
		zapper.Int("NextStageNo", int(myAdv.CurrentStageRow.No)),
	)

	out := &l2c.FAdvMoveTo{
		AdvType:    packet.AdvType,
		StageNo:    myAdv.CurrentStageRow.No,
		StageUs:    cms.FI64Id(myAdv.CurrentStageTime.Unix()),
		SpawnWaves: yard.sYard.SpawnWaves,
		AreaFlag:   int8(myAdv.AreaFlag),
		Difficulty: int32(myAdv.Difficulty),
	}

	c.JSON(http.StatusOK, out)
}

func determinNextStageOnLose(myAdv *genv.FAdvCommon, advType cms.EAdvType,
	repeatArea bool) (*cms.FAdvStageRow, int) {

	if shouldAdvRepeatArea(myAdv, advType, repeatArea, false) {
		nextStage := getFirstStageOfArea(myAdv.CurrentStageRow)
		return nextStage, myAdv.Difficulty
	}

	if gconf.GameRule.AdvRepeatCurrentWhenLose {
		// except last stage(boss)
		lastStageIndex := len(myAdv.CurrentStageRow.AdvAreaNoRow.AdvStageNo) - 1
		if myAdv.CurrentStageRow.StageIndex != int32(lastStageIndex) {
			return myAdv.CurrentStageRow, myAdv.Difficulty
		}
	}

	if myAdv.CurrentStageRow.StageIndex == 0 {
		if !gconf.GameRule.AdvGotoPrevAreaWhenLoseAtFirst {
			return myAdv.CurrentStageRow, myAdv.Difficulty
		}

		prevArea, wrapped := cms.GetPrevArea(myAdv.CurrentStageRow.AdvAreaNoRow, myAdv.Difficulty)
		if prevArea == nil {
			return myAdv.CurrentStageRow, myAdv.Difficulty
		}

		nextStage := prevArea.AdvStageNoRows[0]
		if wrapped {
			return nextStage, myAdv.Difficulty - 1
		}

		return nextStage, myAdv.Difficulty

	}

	nextStage := getFirstStageOfArea(myAdv.CurrentStageRow)
	return nextStage, myAdv.Difficulty
}
*/
