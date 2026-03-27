package checkin

/*
import (
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

type fGetDailyRewardYard struct {
	s   *session.FSession
	day *genv.FDailyCheckIn

	// output
	itemDiff *genv.FItemDiff
}

func handleGetDailyReward(c *gin.Context) {
	packet := &c2l.FCheckInGetDailyReward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateGetDailyRewardPacket(c, packet)
	if yard == nil {
		return
	}

	rtutil.Log(c, zapper.Int("PackNo", int(packet.No)),
		zapper.Int("CheckInStep", yard.day.CheckInStep),
		zapper.Int("RewardedStepBefore", yard.day.RewardedStep))

	rows := yard.day.Row.DailyRewardNoRows
	for i := yard.day.RewardedStep; i < yard.day.CheckInStep; i++ {
		row := rows[i]
		witem.IncItemGroupToDiff(yard.s, &genv.FItem{
			Row:    row.ItemNoRow,
			Amount: int(row.Amount),
		}, yard.itemDiff)
	}

	if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	if err := wdb.RewardDailyCheckIn(yard.s.UserId(), yard.day, yard.itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(yard.s, yard.itemDiff)
	yard.day.RewardedStep = yard.day.CheckInStep

	out := &l2c.FCheckInGetDailyReward{
		DailyCheckIn: toProtoDailyCheckIn(yard.day),
		ItemDiff:     witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func validateGetDailyRewardPacket(c *gin.Context,
	packet *c2l.FCheckInGetDailyReward) *fGetDailyRewardYard {

	s := session.Default(c)

	myCheckIn := s.Store().CheckIn
	if myCheckIn == nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, rtutil.GErrNoCheckIn)
		return nil
	}

	day, ok := myCheckIn.MapByDaily[packet.No]
	if !ok {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoDailyCheckIn)
		return nil
	}

	if day.RewardedStep >= day.CheckInStep {
		rtutil.JsonSerr(c, serr.CodeCheckInNoDailyReward)
	}

	if day.ResetCounter != int(packet.ResetCounter) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrResetCounterMismatch)
		return nil
	}

	if day.ResetCounter != world.ResetCounter(cms.ResetContentCheckInDaily) {
		rtutil.JsonSerr(c, serr.CodeCheckInResetTime)
		return nil
	}

	return &fGetDailyRewardYard{
		s:        s,
		day:      day,
		itemDiff: genv.NewItemDiff(),
	}
}

func checkAndResetDailyCheckIn(userId cms.FUserId, myCheckIn *genv.FCheckIn) error {
	resetCounter := world.ResetCounter(cms.ResetContentCheckInDaily)

	for _, row := range cms.DailyRewardPackArr {
		if row.Order != 1 {
			continue
		}

		err := checkAndResetDailyCheckInGroup(userId, myCheckIn, row, resetCounter)
		if err != nil {
			return err
		}
	}

	return nil
}

func checkAndResetDailyCheckInGroup(userId cms.FUserId, myCheckIn *genv.FCheckIn,
	startRow *cms.FDailyRewardPackRow, resetCounter int) error {

	for i := int(startRow.Index); i < len(cms.DailyRewardPackArr); i++ {
		row := cms.DailyRewardPackArr[i]
		if i != int(startRow.Index) && row.Order == 1 {
			break
		}

		day := myCheckIn.MapByDaily[row.No]
		if day == nil {
			continue
		}

		if day.ResetCounter == resetCounter {
			return nil
		}

		return resetExistingDailyCheckIn(userId, myCheckIn, day, row, resetCounter)
	}

	return createNewDailyCheckIn(userId, myCheckIn, startRow, resetCounter)
}

func resetExistingDailyCheckIn(userId cms.FUserId, myCheckIn *genv.FCheckIn,
	day *genv.FDailyCheckIn, row *cms.FDailyRewardPackRow, resetCounter int) error {

	var checkInStep, rewardedStep int
	newRow := row
	if day.RewardedStep == getMaxDailyCheckInStep(day) {
		checkInStep = 1
		rewardedStep = 0
		newRow = cms.GetNextDailyRewardPackRow(day.Row)
	} else {
		checkInStep = getNextDailyCheckInStep(day)
		rewardedStep = day.RewardedStep
	}

	err := wdb.ResetDailyCheckIn(userId, day, newRow, resetCounter, checkInStep, rewardedStep)
	if err != nil {
		return err
	}

	day.ResetCounter = resetCounter
	day.CheckInStep = checkInStep
	day.RewardedStep = rewardedStep

	if day.Row.Index != newRow.Index {
		delete(myCheckIn.MapByDaily, day.Row.No)
		day.Row = newRow
		myCheckIn.MapByDaily[newRow.No] = day
	}

	return nil
}

func createNewDailyCheckIn(userId cms.FUserId, myCheckIn *genv.FCheckIn,
	startRow *cms.FDailyRewardPackRow, resetCounter int) error {

	day := &genv.FDailyCheckIn{
		Row:          startRow,
		ResetCounter: resetCounter,
		CheckInStep:  1,
		RewardedStep: 0,
	}

	if err := wdb.InsertDailyCheckIn(userId, day); err != nil {
		return err
	}

	myCheckIn.MapByDaily[day.Row.No] = day
	return nil
}

func getNextDailyCheckInStep(day *genv.FDailyCheckIn) int {
	return num.Min(int(day.CheckInStep)+1, getMaxDailyCheckInStep(day))
}

func getMaxDailyCheckInStep(day *genv.FDailyCheckIn) int {
	return len(day.Row.DailyRewardNoRows)
}
*/
