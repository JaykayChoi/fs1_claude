package facility

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfacility"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleBuy(c *gin.Context) {
	packet := &c2l.FFacilityBuy{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	facility := s.Store().Facility
	if facility == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	facilityRow, ok := cms.Facility[packet.FacilityNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	currentCount := len(facility.MapByFacilityNo[packet.FacilityNo])
	if err := cms.CanIncItemAmount(currentCount, 1, cms.GetItemMaxAmount(facilityRow.ItemNoRow)); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeItemLimitExceeded, err)
		return
	}

	itemDiff := genv.NewItemDiff()
	for i, matItemNo := range facilityRow.MaterialItemNos {
		amount := 1
		if i < len(facilityRow.MaterialItemAmounts) {
			amount = int(facilityRow.MaterialItemAmounts[i])
		}
		stackItem := witem.GetStackable(s.Store().Inven, matItemNo)
		if stackItem == nil {
			rtutil.JsonSerr(c, serr.CodeInsufficientItem)
			return
		}
		witem.ConsumeStackItemToDiff(stackItem, amount, itemDiff)
	}

	if len(facilityRow.MaterialItemNos) > 0 {
		if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}
	}

	newFacility := &genv.FFacilityItem{
		Id:    wfacility.GenId(),
		No:    facilityRow.No,
		State: cms.FacilityStateInventory,
		Opt:   "{}",
	}

	if err := wdb.SaveFacilityBuy(s.UserId(), newFacility, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)
	s.Store().Facility.Add(newFacility)

	c.JSON(http.StatusOK, &l2c.FFacilityBuy{
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
		Facility: toProtoFacility(newFacility),
	})
}
