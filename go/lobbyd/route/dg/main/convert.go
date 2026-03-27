package dg_main

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wticket"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleConvertAdTicket(c *gin.Context) {
	packet := &c2l.FDgMainConvertAdTicket{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	myCheckIn := s.Store().CheckIn
	myInven := s.Store().Inven

	rtutil.Log(c, zapper.Int("DgMainCatNo", int(packet.CatNo)))

	catNo := packet.CatNo
	catRow, ok := cms.DgMainCategory[catNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	itemDiff := genv.NewItemDiff()

	adTicket, targetItem, err := world.ConvertAdTicket2ItemTicket(s, catRow.AdTicketNoRow, catRow.ItemTicketNoRow, itemDiff)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
		return
	}

	dbConsume, code := wticket.PrepareConsumeAd(adTicket, s, &s.Store().Hero.ContentStat)
	if code != serr.CodeNoError {
		rtutil.JsonSerr(c, code)
		return
	}

	if err := wdb.ConvertAdTicket(s.UserId(), itemDiff, dbConsume); err != nil {
		rtutil.JsonSerr(c, serr.CodeGeneral)
		return
	}

	wticket.ApplyConsumeAd(adTicket, dbConsume)
	witem.ApplyToInventory(s, itemDiff)

	rtutil.Log(c, zapper.Int("itemNo", int(targetItem.Row.No)), zapper.Int("itemAmount", targetItem.Amount))

	out := &l2c.FDgMainConvertAdTicket{
		CatNo:       catNo,
		ItemStatus:  witem.DiffToProtoStatus(s, itemDiff, myInven),
		AdTickets:   genv.AdToProtoContentTickets(myCheckIn.AdTickets),
		ItemTickets: genv.MapItemProtoToContentTickets(myCheckIn.MapByItemTicket),
	}

	c.JSON(http.StatusOK, out)
}
*/
