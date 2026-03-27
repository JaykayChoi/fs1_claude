package checkin

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wticket"
	"fs1/lobbyd/world/wtrack"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"math"
	"net/http"

	"github.com/gin-gonic/gin"
)

type fSpinRouletteYard struct {
	s          *session.FSession
	inven      *genv.FInven
	itemDiff   *genv.FItemDiff
	packRow    *cms.FRoulettePackRow
	roulette   *genv.FRoulette // only for the roulette saving try count
	itemTicket *genv.FItemTicket
	dbConsume  *wdb.FConsumeItemTicket
}

func handleSpinRoulette(c *gin.Context) {
	packet := &c2l.FCheckInSpinRoulette{}

	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateSpinRoulettePacket(c, packet)
	if yard == nil {
		return
	}

	rng := yard.s.Rng()
	winLucky := rng.Roll10K(yard.packRow.LuckyRatio)
	dice := gazuaRoulette(yard)
	rouletteRow := yard.packRow.RouletteNoRows[dice]

	amount := int(rouletteRow.Amount)
	var displayResults []co.FStackDropItem
	if winLucky {
		luckyAmount := int(math.Ceil(float64(amount) * float64(yard.packRow.Mult-1)))
		displayResults = []co.FStackDropItem{
			{No: rouletteRow.ItemNo, Amount: cms.FI64Id(amount)},
			{No: rouletteRow.ItemNo, Amount: cms.FI64Id(luckyAmount)},
		}
		amount += luckyAmount
	} else {
		displayResults = []co.FStackDropItem{
			{No: rouletteRow.ItemNo, Amount: cms.FI64Id(amount)},
		}
	}

	witem.IncItemGroupToDiff(yard.s, &genv.FItem{
		Row:    rouletteRow.ItemNoRow,
		Amount: amount,
	}, yard.itemDiff)

	if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	rtutil.Log(c,
		zapper.Int("RouletteNo", int(rouletteRow.No)),
		zapper.Bool("Lucky", winLucky))

	if err := wdb.RewardRoulette(&wdb.FRewardRoulette{
		UserId:   yard.s.UserId(),
		ItemDiff: yard.itemDiff,
		Roulette: yard.roulette,
		Consume:  yard.dbConsume,
	}); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wticket.ApplyConsumeItem(yard.itemTicket, yard.dbConsume)

	tryCount := int32(0)

	if yard.roulette != nil {
		yard.roulette.TryCount++
		yard.s.Store().CheckIn.Roulettes[yard.packRow.No] = yard.roulette

		if yard.packRow.RouletteType == cms.RouletteTypeEventDiamond {
			notifier.SendItemBroadcasting(yard.s.Store().UserProfile.Name, rouletteRow.ItemNo, amount,
				yard.s.ServerId())
		}

		tryCount = int32(yard.roulette.TryCount)
	}

	out := &l2c.FCheckInSpinRoulette{
		PackNo:         packet.PackNo,
		No:             rouletteRow.No,
		Lucky:          winLucky,
		DisplayResults: displayResults,
		ItemTicket:     genv.ToProtoContentTicket(yard.itemTicket),
		ItemStatus:     witem.DiffToProtoStatus(yard.s, yard.itemDiff, yard.inven),
		RouletteIndex:  int32(dice), // 개발 편의를 위한 필드
		TryCount:       tryCount,
	}

	c.JSON(http.StatusOK, out)
}

func validateSpinRoulettePacket(c *gin.Context,
	packet *c2l.FCheckInSpinRoulette) *fSpinRouletteYard {

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	myCheckIn := s.Store().CheckIn
	myInven := s.Store().Inven

	ticket := myCheckIn.MapByItemTicket[packet.ItemTicketNo]
	if ticket == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrNoTicket)
		return nil
	}

	packRow := cms.RoulettePack[packet.PackNo]
	if packRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoRoulette)
		return nil
	}

	if packRow.ContentTicketNo != packet.ItemTicketNo {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrTicketMismatch)
		return nil
	}

	if !wunlock.IsRouletteUnlocked(packRow.UnlockNoRow, s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return nil
	}

	if !isRouletteInPeriod(packRow) {
		rtutil.JsonSerr(c, serr.CodeUnusablePeriod)
		return nil
	}

	itemDiff := genv.NewItemDiff()
	dbConsume, code := wticket.PrepareConsumeItem(ticket, c, s, &s.Store().Hero.ContentStat, itemDiff)

	if code != serr.CodeNoError {
		rtutil.JsonSerr(c, code)
		return nil
	}

	return &fSpinRouletteYard{
		s:          s,
		inven:      myInven,
		itemDiff:   itemDiff,
		packRow:    packRow,
		roulette:   getRouletteToSave(packRow, myCheckIn),
		itemTicket: ticket,
		dbConsume:  dbConsume,
	}
}

func isRouletteInPeriod(packRow *cms.FRoulettePackRow) bool {
	if packRow.RouletteType != cms.RouletteTypeEventDiamond {
		return true
	}

	return wtrack.IsMonthlyQuestPackInPeriod(packRow.QuestPackNoRow)
}

func getRouletteToSave(packRow *cms.FRoulettePackRow, myCheckIn *genv.FCheckIn) *genv.FRoulette {
	if packRow.RouletteType != cms.RouletteTypeEventDiamond {
		return nil
	}

	resetCounter := wticket.GetResetCounter(packRow.ContentTicketNoRow)
	roulette := myCheckIn.Roulettes[packRow.No]

	if roulette == nil || roulette.ResetCounter != resetCounter {
		return &genv.FRoulette{
			Row:          packRow,
			ResetCounter: resetCounter,
		}
	}

	return roulette
}

func gazuaRoulette(yard *fSpinRouletteYard) int {
	if yard.roulette == nil {
		return yard.s.Rng().Index10K(yard.packRow.Weights)
	}

	weights := cms.GetRouletteWeights(yard.packRow, yard.roulette.TryCount+1)
	return yard.s.Rng().Index10K(weights)
}
*/
