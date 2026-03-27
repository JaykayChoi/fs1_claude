package pvp_arena

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package pvp_arena

import (
	"encoding/json"
	"errors"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wpvp"
	"fs1/lobbyd/world/wticket"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

var gErrNoLookup = errors.New("no lookup")

type FRawArenaEnter struct {
	ItemTicket  co.FContentTicket
	ItemDiff    []co.FItem
	TrackDiff   co.FTrackDiff
	ArenaPackNo cms.FArenaPackNo
	UserId      cms.FUserId
	Basic       *co.FLookupBasic
	Preset      json.RawMessage
	Talent      json.RawMessage
	Mastery     json.RawMessage
	Equip       json.RawMessage
	Skill       json.RawMessage
	Job         json.RawMessage
	Mate        json.RawMessage
	Dg          json.RawMessage
	Maseki      json.RawMessage
}

func handleEnter(c *gin.Context) {
	packet := &c2l.FPvpArenaEnter{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateAfterHome(c, packet.ArenaPackNo)
	if yard == nil {
		return
	}

	itemDiff := genv.NewItemDiff()
	trackDiff := genv.NewTrackDiff(yard.s, cms.QuestDomainGlobal)

	ticket, err := getArenaTicket(yard)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	dbConsume, code := wticket.PrepareConsumeItem(ticket, c, yard.s,
		&yard.s.Store().Hero.ContentStat, itemDiff)
	if code != serr.CodeNoError {
		rtutil.JsonSerr(c, code)
		return
	}

	myArena := yard.s.Store().Hero.Pvp.Arena
	lp, srr := wpvp.GetArenaPlayerToEnter(myArena, yard.packRow.RankingType, packet.UserId,
		packet.IsRevenge)

	if srr != nil {
		rtutil.JsonSerrFull(c, srr)
		return
	}

	wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeArenaEnter, 1, 0, 0, trackDiff)

	if err := wdb.EnterPvpArena(yard.s.UserId(), itemDiff, dbConsume, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	world.UpdateHeroStat(yard.s, true)

	witem.ApplyToInventory(yard.s, itemDiff)
	wticket.ApplyConsumeItem(ticket, dbConsume)
	wtrack.ApplyTrackDiff(yard.s, trackDiff)

	myArena.OppLp = lp

	rtutil.Log(c,
		zapper.Int("TicketNo", int(ticket.Row.No)),
		zapper.Int("TicketAmount", ticket.GetAmount()),
		zapper.String("OppNickname", lp.Nickname),
	)

	out := &FRawArenaEnter{
		ItemTicket:  genv.ToProtoContentTicket(ticket),
		ItemDiff:    witem.ItemDiffToProtoItems(yard.s, itemDiff),
		TrackDiff:   genv.ToProtoTrackDiff(trackDiff),
		ArenaPackNo: packet.ArenaPackNo,
		UserId:      packet.UserId,
		Basic:       &lp.FLookupBasic,
		Preset:      lp.Preset,
		Talent:      lp.Talent,
		Mastery:     lp.Mastery,
		Equip:       lp.Equip,
		Skill:       lp.Skill,
		Job:         lp.Job,
		Mate:        lp.Mate,
		Dg:          lp.Dg,
		Maseki:      lp.Maseki,
	}

	c.JSON(http.StatusOK, out)
}

func getArenaTicket(yard *fAfterHomeYard) (*genv.FItemTicket, error) {
	ticketNo := yard.packRow.ArenaPackNoRow.ContentTicketNo

	ticket := yard.s.Store().CheckIn.MapByItemTicket[ticketNo]
	if ticket == nil {
		return nil, rtutil.GErrNoTicket
	}

	return ticket, nil
}
*/
