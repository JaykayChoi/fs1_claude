package dg_ant

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wticket"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleBuyFacility(c *gin.Context) {
	packet := &c2l.FDgBuyFacility{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	myInven := s.Store().Inven
	myDungeon := s.Store().Dungeon
	myCheckIn := s.Store().CheckIn

	facilityNo := packet.FacilityNo
	row, ok := cms.DgAnt04[facilityNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	if _, ok := myDungeon.Facilities[facilityNo]; ok {
		err := fmt.Errorf("Facility is already owned: %d", facilityNo)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	itemDiff := genv.NewItemDiff()

	enchantRow, err := cms.GetDgEnchantRowByLv(row.DgEnchantPackNo, 1)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}
	consumeItem := witem.GetStackable(myInven, enchantRow.ReqItemNo)
	if consumeItem == nil {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return
	}
	witem.ConsumeStackItemToDiff(consumeItem, int(enchantRow.ReqItemAmount), itemDiff)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	dbFacility := &wdb.FDbDgFacility{
		No: facilityNo,
		Lv: 1,
	}

	cstat := world.GetContentStatWithOneMoreFacility(s, dbFacility)
	resetTickets, err := wticket.ResetExistingTickets(c, s, cstat, itemDiff)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	if len(myDungeon.Facilities) == 0 {
		if err := wdb.InsertDgFacility(s.UserId(), facilityNo, dbFacility, itemDiff, resetTickets); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
			return
		}
	} else {
		dbFacilities := prepareDbFacilitiesToUpdate(myDungeon.Facilities, facilityNo, dbFacility)
		if err := wdb.UpdateDgFacilities(s.UserId(), dbFacilities, itemDiff, resetTickets); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
			return
		}
	}

	cand := &genv.FDgFacilityEx{
		FDgFacility: co.FDgFacility{
			No: facilityNo,
			Lv: dbFacility.Lv,
		},
		Row: row,
	}
	myDungeon.Facilities[facilityNo] = cand
	witem.ApplyToInventory(s, itemDiff)
	wticket.ApplyResetTickets(myCheckIn, resetTickets)

	// content state는 즉시 업데이트한다.
	world.UpdateContentStat(s, genv.ContentStatFlagFacility)

	out := &l2c.FDgBuyFacility{
		Facility:    cand.FDgFacility,
		ItemStatus:  witem.DiffToProtoStatus(s, itemDiff, myInven),
		AdTickets:   genv.AdToProtoContentTickets(myCheckIn.AdTickets),
		ItemTickets: genv.MapItemProtoToContentTickets(myCheckIn.MapByItemTicket),
	}

	c.JSON(http.StatusOK, out)
}

func prepareDbFacilitiesToUpdate(facilities genv.FDgAntFacilities, facilityNo cms.FDgAnt04No, dbFacility *wdb.FDbDgFacility) wdb.FDbDgFacilities {
	ret := make(wdb.FDbDgFacilities)

	for k, v := range facilities {
		if k == facilityNo {
			continue
		}
		ret[int32(k)] = wdb.FDbDgFacility{
			Lv: v.Lv,
		}
	}

	ret[int32(facilityNo)] = *dbFacility

	return ret
}
*/
