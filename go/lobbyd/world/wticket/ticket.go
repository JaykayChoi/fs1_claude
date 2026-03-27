package wticket

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/timeop"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/serr"
	"time"

	"github.com/gin-gonic/gin"
)

func GetResetCounter(row *cms.FContentTicketRow) int {
	content, ok := cms.TicketResetCycleToResetContent(row.ResetCycle)
	if !ok {
		panic(fmt.Sprintf("unknown reset cycle of ContentTicket %d", row.No))
	}

	return genv.GResetCounter(content)
}

func ResetExistingTickets(c *gin.Context, s *session.FSession,
	stat *cms.FContentStat, itemDiff *genv.FItemDiff) (*wdb.FResetTickets, error) {

	myCheckIn := s.Store().CheckIn

	ret := &wdb.FResetTickets{
		ResetAdTickets:   make([]*wdb.FResetAdTicket, 0),
		ResetItemTickets: make([]*wdb.FResetItemTicket, 0),
	}

	for _, ticket := range myCheckIn.AdTickets {
		if dbReset := PrepareResetAd(ticket, stat); dbReset != nil {
			ret.ResetAdTickets = append(ret.ResetAdTickets, dbReset)
		}
	}

	for _, ticket := range myCheckIn.MapByItemTicket {
		if dbReset := PrepareResetItem(ticket, c, s, stat, itemDiff); dbReset != nil {
			ret.ResetItemTickets = append(ret.ResetItemTickets, dbReset)
		}
	}

	if len(itemDiff.OverflowItems) > 0 {
		return nil, fmt.Errorf("item ticket overflow: %v", itemDiff.OverflowItems)
	}

	return ret, nil
}

// returns nil if no reset is needed
func PrepareResetAd(ticket *genv.FAdTicket, stat *cms.FContentStat) *wdb.FResetAdTicket {
	row := ticket.GetRow()
	if row.ContentTicketType == cms.ContentTicketTypeAdReset {
		ret := prepareResetOfAdReset(ticket, stat)
		if ret == nil {
			// 티켓에 content stat에 의한 효과 적용
			ticket.SetMaxAmountBoost(stat)
		}
		return ret
	}

	panic("reset ad invalid ticket type")
}

func PrepareResetItem(ticket *genv.FItemTicket, c *gin.Context,
	s *session.FSession, stat *cms.FContentStat, itemDiff *genv.FItemDiff) *wdb.FResetItemTicket {

	row := ticket.GetRow()
	switch row.ContentTicketType {
	case cms.ContentTicketTypeItemReset:
		ret := prepareResetOfItemReset(ticket, c, s, stat, itemDiff)
		if ret == nil {
			ticket.SetMaxAmountBoost(stat)
		}
		return ret
	case cms.ContentTicketTypeItemRegen:
		ret := prepareResetOfItemRegen(ticket, c, s, stat, itemDiff)
		if ret == nil {
			ticket.SetMaxAmountBoost(stat)
			ticket.SetDurationBoost(stat)
		}
		return ret
	}

	panic("reset item invalid ticket type")
}

func ApplyResetTickets(myCheckIn *genv.FCheckIn, dbResetTickets *wdb.FResetTickets) {
	for _, dbAdReset := range dbResetTickets.ResetAdTickets {
		for _, ticket := range myCheckIn.AdTickets {
			if ticket.Row.No == dbAdReset.Row.No {
				ApplyResetAd(ticket, dbAdReset)
				break
			}
		}
	}
	for _, dbItemReset := range dbResetTickets.ResetItemTickets {
		ticket := myCheckIn.MapByItemTicket[dbItemReset.Row.No]
		if ticket != nil {
			ApplyResetItem(ticket, dbItemReset)
		}
	}
}

func ApplyResetAd(ticket *genv.FAdTicket, dbReset *wdb.FResetAdTicket) {
	ticket.SetResetCounter(dbReset.ResetCounter)
	ticket.SetResetTime(dbReset.ResetTime)
	ticket.SetAmount(int(dbReset.Row.MaxTicketAmount) + dbReset.MaxAmountBoost)
	ticket.SetMaxAmountBoostByValue(dbReset.MaxAmountBoost)
	ticket.OnApplied()
}

func ApplyResetItem(ticket *genv.FItemTicket, dbReset *wdb.FResetItemTicket) {
	ticket.SetResetCounter(dbReset.ResetCounter)
	ticket.SetResetTime(dbReset.ResetTime)
	ticket.SetMaxAmountBoostByValue(dbReset.MaxAmountBoost)
	ticket.SetDurationBoostByValue(dbReset.DurationBoost)
}

func PrepareConsumeAd(ticket *genv.FAdTicket, s *session.FSession,
	stat *cms.FContentStat) (*wdb.FConsumeAdTicket, serr.ECodeType) {

	row := ticket.GetRow()
	if row.ContentTicketType == cms.ContentTicketTypeAdReset {
		if err := genv.GConsumeAd(s); err != nil {
			return nil, serr.CodeUnavailable
		}
		ret, err := prepareConsumeOfAdReset(ticket, stat)
		if ret == nil {
			ticket.SetMaxAmountBoost(stat)
		}
		return ret, err
	}

	panic("consume ad invalid ticket type")
}

func PrepareConsumeItem(ticket *genv.FItemTicket, c *gin.Context, s *session.FSession,
	stat *cms.FContentStat, itemDiff *genv.FItemDiff) (*wdb.FConsumeItemTicket, serr.ECodeType) {

	return PrepareMultipleConsumeItem(ticket, c, s, stat, itemDiff, 1)
}

func PrepareMultipleConsumeItem(ticket *genv.FItemTicket, c *gin.Context, s *session.FSession,
	stat *cms.FContentStat, itemDiff *genv.FItemDiff, cost int) (*wdb.FConsumeItemTicket, serr.ECodeType) {

	row := ticket.GetRow()

	if row.ContentTicketType == cms.ContentTicketTypeItemReset {
		ret, errCode := prepareConsumeOfItemReset(ticket, c, s, stat, itemDiff, cost)
		if ret == nil {
			ticket.SetMaxAmountBoost(stat)
		}
		return ret, errCode
	}
	if row.ContentTicketType == cms.ContentTicketTypeItemRegen {
		ret, errCode := prepareConsumeOfItemRegen(ticket, c, s, stat, itemDiff, cost)
		if ret == nil {
			ticket.SetMaxAmountBoost(stat)
			ticket.SetDurationBoost(stat)
		}
		return ret, errCode
	}

	panic("consume item invalid ticket type")
}

func ApplyConsumeAd(ticket *genv.FAdTicket, dbConsume *wdb.FConsumeAdTicket) {
	if dbConsume == nil {
		return
	}

	ticket.SetAmount(int(dbConsume.Amount))
	ticket.SetConsumedTime(dbConsume.ConsumedTime)
	ticket.SetResetCounter(dbConsume.ResetCounter)
	ticket.SetResetTime(dbConsume.ResetTime)
	ticket.SetMaxAmountBoostByValue(dbConsume.MaxAmountBoost)
	ticket.OnApplied()
}

func ApplyConsumeItem(ticket *genv.FItemTicket, dbConsume *wdb.FConsumeItemTicket) {
	if dbConsume == nil {
		return
	}

	ticket.SetConsumedTime(dbConsume.ConsumedTime)
	ticket.SetResetCounter(dbConsume.ResetCounter)
	ticket.SetResetTime(dbConsume.ResetTime)
	ticket.SetMaxAmountBoostByValue(dbConsume.MaxAmountBoost)
	ticket.SetDurationBoostByValue(dbConsume.DurationBoost)
}

func prepareResetOfAdReset(ticket *genv.FAdTicket, stat *cms.FContentStat) *wdb.FResetAdTicket {
	resetCounter, resetTime := clacReset(ticket)
	if resetCounter == 0 {
		return nil
	}

	row := ticket.GetRow()

	return &wdb.FResetAdTicket{
		Row:          row,
		ResetCounter: resetCounter,
		ResetTime:    resetTime,
		// Boost
		MaxAmountBoost: genv.GetTicketContentStatEffect(stat, row.MaxAmountBoost),
	}
}

func prepareResetOfItemReset(ticket *genv.FItemTicket, c *gin.Context, s *session.FSession,
	stat *cms.FContentStat, itemDiff *genv.FItemDiff) *wdb.FResetItemTicket {

	resetCounter, resetTime := clacReset(ticket)
	if resetCounter == 0 {
		return nil
	}

	row := ticket.GetRow()
	maxAmountBoost := genv.GetTicketContentStatEffect(stat, row.MaxAmountBoost)
	amount := int(ticket.GetRow().MaxTicketAmount) + maxAmountBoost - ticket.GetAmount()

	if amount > 0 {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    ticket.GetRow().TicketItemNoRow,
			Amount: amount,
		}, itemDiff)

		if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
			return nil
		}
	}

	return &wdb.FResetItemTicket{
		Row:          ticket.GetRow(),
		ResetCounter: resetCounter,
		ResetTime:    resetTime,
		// Boost
		MaxAmountBoost: maxAmountBoost,
	}
}

func prepareResetOfItemRegen(ticket *genv.FItemTicket, c *gin.Context, s *session.FSession,
	stat *cms.FContentStat, itemDiff *genv.FItemDiff) *wdb.FResetItemTicket {

	row := ticket.GetRow()
	maxAmountBoost := genv.GetTicketContentStatEffect(stat, row.MaxAmountBoost)
	durationBoost := genv.GetTicketContentStatEffect(stat, row.DurationBoost)

	amount, resetTime := calcRegen(ticket, maxAmountBoost, durationBoost)
	if amount == 0 {
		return nil
	}

	witem.IncItemGroupToDiff(s, &genv.FItem{
		Row:    ticket.GetRow().TicketItemNoRow,
		Amount: amount,
	}, itemDiff)

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		return nil
	}

	return &wdb.FResetItemTicket{
		Row:          ticket.GetRow(),
		ResetCounter: 0,
		ResetTime:    resetTime,
		// Boost
		MaxAmountBoost: maxAmountBoost,
		DurationBoost:  durationBoost,
	}
}

func prepareConsumeOfAdReset(ticket *genv.FAdTicket, stat *cms.FContentStat) (*wdb.FConsumeAdTicket, serr.ECodeType) {
	row := ticket.GetRow()
	maxAmountBoost := genv.GetTicketContentStatEffect(stat, row.MaxAmountBoost)

	isWait, consumedTime := shouldWait(ticket)
	if isWait {
		return nil, serr.CodeTicketWaitTime
	}

	resetCounter, _ := clacReset(ticket)

	newAmount := 0

	if resetCounter == 0 {
		newAmount = ticket.GetAmount()
		resetCounter = ticket.GetResetCounter()
	} else {
		newAmount = int(row.MaxTicketAmount) + maxAmountBoost
	}

	if newAmount == 0 {
		return nil, serr.CodeInsufficientTicket
	}

	newAmount--

	return &wdb.FConsumeAdTicket{
		Row:          row,
		Amount:       newAmount,
		ConsumedTime: consumedTime,
		ResetCounter: resetCounter,
		ResetTime:    consumedTime,
		IsLoaded:     ticket.IsDbLoaded(),
		// Boost
		MaxAmountBoost: maxAmountBoost,
	}, serr.CodeNoError
}

func prepareConsumeOfItemReset(ticket *genv.FItemTicket, c *gin.Context, s *session.FSession,
	stat *cms.FContentStat, itemDiff *genv.FItemDiff, cost int) (*wdb.FConsumeItemTicket, serr.ECodeType) {
	row := ticket.GetRow()
	maxAmountBoost := genv.GetTicketContentStatEffect(stat, row.MaxAmountBoost)

	isWait, consumedTime := shouldWait(ticket)
	if isWait {
		return nil, serr.CodeTicketWaitTime
	}

	resetCounter, _ := clacReset(ticket)

	newAmount := 0

	if resetCounter == 0 {
		newAmount = ticket.GetAmount()
		resetCounter = ticket.GetResetCounter()
	} else {
		newAmount = num.Max(int(row.MaxTicketAmount)+maxAmountBoost, ticket.GetAmount())
	}

	if newAmount == 0 {
		return nil, serr.CodeInsufficientTicket
	}

	newAmount -= cost
	deltaAmount := newAmount - ticket.GetAmount()
	if deltaAmount < 0 {
		witem.ConsumeStackItemToDiff(ticket.Item, -deltaAmount, itemDiff)
	} else if deltaAmount > 0 {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    row.TicketItemNoRow,
			Amount: deltaAmount,
		}, itemDiff)
	}

	if err := witem.ValidateOptionalDiff(c, s, itemDiff); err != nil {
		return nil, err.Code()
	}

	return &wdb.FConsumeItemTicket{
		Row:            row,
		ConsumedTime:   consumedTime,
		ResetCounter:   resetCounter,
		ResetTime:      consumedTime,
		MaxAmountBoost: maxAmountBoost,
	}, serr.CodeNoError
}

func prepareConsumeOfItemRegen(ticket *genv.FItemTicket, c *gin.Context, s *session.FSession,
	stat *cms.FContentStat, itemDiff *genv.FItemDiff, cost int) (*wdb.FConsumeItemTicket, serr.ECodeType) {
	row := ticket.GetRow()
	maxAmountBoost := genv.GetTicketContentStatEffect(stat, row.MaxAmountBoost)
	durationBoost := genv.GetTicketContentStatEffect(stat, row.DurationBoost)

	isWait, consumedTime := shouldWait(ticket)
	if isWait {
		return nil, serr.CodeTicketWaitTime
	}

	amount, resetTime := calcRegen(ticket, maxAmountBoost, durationBoost)

	newAmount := amount + ticket.GetAmount()
	if newAmount == 0 {
		return nil, serr.CodeInsufficientTicket
	}

	newAmount -= cost
	deltaAmount := newAmount - ticket.GetAmount()
	if deltaAmount < 0 {
		witem.ConsumeStackItemToDiff(ticket.Item, -deltaAmount, itemDiff)
	} else if deltaAmount > 0 {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    row.TicketItemNoRow,
			Amount: deltaAmount,
		}, itemDiff)
	}

	if err := witem.ValidateOptionalDiff(c, s, itemDiff); err != nil {
		return nil, err.Code()
	}

	return &wdb.FConsumeItemTicket{
		Row:            row,
		ConsumedTime:   consumedTime,
		ResetCounter:   0,
		ResetTime:      resetTime,
		MaxAmountBoost: maxAmountBoost,
		DurationBoost:  durationBoost,
	}, serr.CodeNoError
}

// returns reset counter and reset time to store
// if reset counter is zero, no reset is needed
func clacReset(ticket genv.IContentTicket) (int, time.Time) {
	row := ticket.GetRow()
	dbNow := timeop.UnixSecNow()

	resetCounter := GetResetCounter(row)

	if ticket.GetResetCounter() == resetCounter {
		return 0, dbNow
	}

	if !ticket.IsDbLoaded() {
		ticket.SetResetCounter(resetCounter)
		ticket.SetResetTime(timeop.UnixSecNow())
		return 0, dbNow
	}

	return resetCounter, dbNow
}

// returns amount to regen and reset time to store
// if amount is zero, no regen is needed
func calcRegen(ticket genv.IContentTicket, maxAmountBoost int, durationBoost int) (int, time.Time) {
	row := ticket.GetRow()
	dbNow := timeop.UnixSecNow()

	room := int(ticket.GetRow().MaxTicketAmount) + maxAmountBoost - ticket.GetAmount()
	if room <= 0 {
		return 0, dbNow
	}

	prevResetTime := ticket.GetResetTime()
	// cms test에서 DurationTime > durationBoost 임을 보장함 (유닛 테스트 예외)
	duration := int64(row.DurationTime) - int64(durationBoost)
	if duration <= 0 {
		return room, dbNow
	}
	cycle := timeop.UnixSecInterval(dbNow, prevResetTime) / duration
	if cycle <= 0 {
		return 0, prevResetTime
	}

	resetTime := prevResetTime.Add(time.Duration(int(cycle*duration)) * time.Second)
	amount := num.Clamp(int(cycle), 0, room)
	return amount, resetTime
}

func shouldWait(ticket genv.IContentTicket) (bool, time.Time) {
	row := ticket.GetRow()
	dbNow := timeop.UnixSecNow()

	if row.WaitTime == 0 {
		return false, dbNow
	}

	if gconf.CheatBypassTicketWaitTime.Load() {
		return false, dbNow
	}

	return int(dbNow.Sub(ticket.GetConsumedTime()).Seconds()) < int(row.WaitTime), dbNow
}
*/
