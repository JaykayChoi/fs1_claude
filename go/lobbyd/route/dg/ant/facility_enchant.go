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
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleEnchantFacility(c *gin.Context) {
	packet := &c2l.FDgEnchantFacility{}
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

	facilityNo := packet.FacilityNo
	facility, ok := myDungeon.Facilities[facilityNo]
	if !ok {
		err := fmt.Errorf("Facility is not owned: %d", facilityNo)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	itemDiff := genv.NewItemDiff()

	enchantRow, err := cms.GetDgEnchantRowByLv(facility.Row.DgEnchantPackNo, facility.Lv+1)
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
		Lv: facility.Lv,
	}
	dbFacility.Lv = facility.Lv + 1

	dbFacilities := prepareDbFacilitiesToUpdate(myDungeon.Facilities, facilityNo, dbFacility)
	if err := wdb.UpdateDgFacilities(s.UserId(), dbFacilities, itemDiff, nil); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	cand := &genv.FDgFacilityEx{
		FDgFacility: co.FDgFacility{
			No: facilityNo,
			Lv: dbFacility.Lv,
		},
		Row: facility.Row,
	}
	myDungeon.Facilities[facilityNo] = cand
	witem.ApplyToInventory(s, itemDiff)

	// facility update에서는 content stat의 변화가 없다.
	// hero state는 dirty flag만 켠다.
	world.SetHeroStatDirty(s, genv.HeroStatFlagDg)

	out := &l2c.FDgEnchantFacility{
		Facility: cand.FDgFacility,
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}

	c.JSON(http.StatusOK, out)
}
*/
