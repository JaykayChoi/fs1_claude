package facility

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfacility"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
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
	}
	// Initialize opt through the setter so the parsed storageLevel cache is
	// populated. Storage facilities start at level 1; all others get "{}".
	newFacility.SetOpt(wfacility.InitialOpt(facilityRow))

	if err := wdb.SaveFacilityBuy(s.UserId(), newFacility, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFacilitySaveFailed, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)
	s.Store().Facility.Add(newFacility)

	// GetItem 적립 훅 (GO_RULE.md standing rule) — 시설 구매는 시설의 backing item
	// number(facilityRow.ItemNoRow.No)로 적립한다. FacilityNo 가 아님 — GetItem 키는 ItemNo.
	// (소모한 재료는 미적립 — spend 는 향후 SpendItem 타입의 몫)
	if err := wtrack.AccumulateGetItems(s,
		[]*genv.FItem{{Row: facilityRow.ItemNoRow, Amount: 1}}); err != nil {
		zapper.Error("Failed to accumulate get-item track on facility buy",
			"Error", err.Error(), "UserId", s.NumUserId())
	}

	c.JSON(http.StatusOK, &l2c.FFacilityBuy{
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
		Facility: wfacility.ToProtoFacility(newFacility),
	})
}
