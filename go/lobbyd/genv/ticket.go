package genv

// FS1: 이전 프로젝트의 티켓 시스템 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"time"
)

type IContentTicket interface {
	GetRow() *cms.FContentTicketRow
	GetMaxAmountBoost() int
	GetDurationBoost() int
	GetAmount() int
	GetConsumedTime() time.Time
	GetResetCounter() int
	GetResetTime() time.Time
	IsDbLoaded() bool

	SetAmount(int)
	SetResetCounter(int)
	SetResetTime(time.Time)
	SetConsumedTime(time.Time)
	OnApplied()
}

type FCoreTicket struct {
	Row          *cms.FContentTicketRow
	ConsumedTime time.Time
	ResetCounter int
	ResetTime    time.Time
	// api를 통해 값을 설정하게 가져가도록 private으로 설정
	maxAmountBoost int
	durationBoost  int
}

type FAdTicket struct {
	FCoreTicket

	Amount   int
	IsLoaded bool
}

type FItemTicket struct {
	FCoreTicket

	Item *FStackItem
}

func NewItemTicket(item *FStackItem) *FItemTicket {
	return &FItemTicket{
		Item: item,
		FCoreTicket: FCoreTicket{
			Row: item.Row.ContentTicketNoRow,
		},
	}
}

func GetAdTicket(myCheckIn *FCheckIn, no cms.FContentTicketNo) *FAdTicket {
	for _, ticket := range myCheckIn.AdTickets {
		if ticket.Row.No == no {
			return ticket
		}
	}
	return nil
}

func (this *FAdTicket) GetMaxAmountBoost() int {
	return this.maxAmountBoost
}

func (this *FAdTicket) SetMaxAmountBoost(stat *cms.FContentStat) {
	this.maxAmountBoost = GetTicketContentStatEffect(stat, this.Row.MaxAmountBoost)
}

func (this *FAdTicket) SetMaxAmountBoostByValue(amount int) {
	this.maxAmountBoost = amount
}

func (this *FAdTicket) GetDurationBoost() int {
	return 0
}

func (this *FAdTicket) SetDurationBoost(myHero *FHero, duration int) {
}

func (this *FAdTicket) GetAmount() int {
	return this.Amount
}

func (this *FAdTicket) SetAmount(amount int) {
	this.Amount = amount
}

func (this *FAdTicket) IsDbLoaded() bool {
	return this.IsLoaded
}

func (this *FAdTicket) OnApplied() {
	this.IsLoaded = true
}

func (this *FItemTicket) GetMaxAmountBoost() int {
	return this.maxAmountBoost
}

func (this *FItemTicket) SetMaxAmountBoost(stat *cms.FContentStat) {
	this.maxAmountBoost = GetTicketContentStatEffect(stat, this.Row.MaxAmountBoost)
}

func (this *FItemTicket) SetMaxAmountBoostByValue(amount int) {
	this.maxAmountBoost = amount
}

func (this *FItemTicket) GetDurationBoost() int {
	return this.durationBoost
}

func (this *FItemTicket) SetDurationBoost(stat *cms.FContentStat) {
	this.durationBoost = GetTicketContentStatEffect(stat, this.Row.DurationBoost)
}

func (this *FItemTicket) SetDurationBoostByValue(amount int) {
	this.durationBoost = amount
}

func (this *FItemTicket) GetAmount() int {
	return this.Item.Amount
}

func (this *FItemTicket) SetAmount(_ int) {
	// this is ignored, done by item system
}

func (this *FItemTicket) IsDbLoaded() bool {
	return true
}

func (this *FItemTicket) OnApplied() {
}

func (this *FCoreTicket) GetRow() *cms.FContentTicketRow {
	return this.Row
}

func (this *FCoreTicket) GetConsumedTime() time.Time {
	return this.ConsumedTime
}

func (this *FCoreTicket) GetResetCounter() int {
	return this.ResetCounter
}

func (this *FCoreTicket) GetResetTime() time.Time {
	return this.ResetTime
}

func (this *FCoreTicket) SetResetCounter(resetCounter int) {
	this.ResetCounter = resetCounter
}

func (this *FCoreTicket) SetResetTime(resetTime time.Time) {
	this.ResetTime = resetTime
}

func (this *FCoreTicket) SetConsumedTime(consumedTime time.Time) {
	this.ConsumedTime = consumedTime
}

func newDefaultAdTickets() []*FAdTicket {
	tickets := make([]*FAdTicket, len(cms.AdTicketRows))
	for i, row := range cms.AdTicketRows {
		tickets[i] = &FAdTicket{
			FCoreTicket: FCoreTicket{
				Row: row,
			},
			Amount: int(row.MaxTicketAmount),
		}
	}
	return tickets
}

func GetTicketContentStatEffect(stat *cms.FContentStat, typ cms.EContentStatType) int {
	return int(stat[typ])
}
*/
