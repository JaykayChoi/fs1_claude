package facility

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfacility"
	"fs1/lobbyd/world/wfleet"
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

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	facility := s.Store().Facility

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

	// Consume materials itemstore-first, drawing any shortfall from the FirstFleet's
	// 선창 (cargo) when docked at the homestead (cargo fallback). The helper REPLACES
	// the old per-material GetStackable+ConsumeStackItemToDiff loop: a material absent
	// from the itemstore but present in docked cargo is now valid. The inventory part
	// still flows through ValidateDiff below exactly as before.
	needByNo := witem.FoldMaterialNeeds(facilityRow.MaterialItemNos, facilityRow.MaterialItemAmounts)
	itemDiff, newCargo, cargoChanged := witem.ConsumeWithCargoFallback(s.Store(), needByNo)

	// Validate the inventory part with ValidateOptionalDiff (NOT ValidateDiff): when the
	// 선창 cargo covered the ENTIRE cost (invPart==0 for every material), itemDiff is empty
	// yet the consume is valid — ValidateDiff would reject that empty diff as CodeUnavailable.
	// ValidateOptionalDiff still runs the storage gate and the insufficiency path (the helper
	// marks InsufficientItems when itemstore+cargo cannot cover a material), so a true shortfall
	// is still rejected with CodeInsufficientItem.
	if len(facilityRow.MaterialItemNos) > 0 {
		if err := witem.ValidateOptionalDiff(c, s, itemDiff); err != nil {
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

	// GetItem 적립 (GO_RULE.md standing rule) — 시설 구매는 시설의 backing item
	// number(facilityRow.ItemNoRow.No)로 적립한다. FacilityNo 가 아님 — GetItem 키는 ItemNo.
	// (소모한 재료는 미적립 — spend 는 향후 SpendItem 타입의 몫.) 단일 트랜잭션: trackDiff 를
	// 미리 만들어 SaveFacilityBuy 의 동일 tx 에 동봉하고(예전 별도 tx 의 AccumulateGetItems
	// 제거), tx 성공 후 메모리에 반영한다.
	trackDiff := genv.NewTrackDiff()
	wtrack.AccumulateToDiff(s, cms.TrackingTypeGetItem, 1, int(facilityRow.ItemNoRow.No), 0, trackDiff)

	// FirstFleet idx for the cargo UPDATE (only used when cargoChanged). nil fleet ⇒
	// cargoChanged is false (the helper never draws cargo without a docked fleet).
	fleet := wfleet.FirstFleet(s.Store())
	var fleetIdx cms.FDefaultFleetNo
	if fleet != nil {
		fleetIdx = fleet.Idx
	}

	if err := wdb.SaveFacilityBuy(s.UserId(), newFacility, itemDiff, trackDiff,
		fleetIdx, newCargo, cargoChanged); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFacilitySaveFailed, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)
	s.Store().Facility.Add(newFacility)
	wtrack.ApplyTrackDiff(s, trackDiff)
	// Mirror the cargo decrement to memory only when cargo was drawn (GO_RULE step 5).
	if cargoChanged && fleet != nil {
		fleet.Cargo = newCargo
	}

	out := &l2c.FFacilityBuy{
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
		Facility: wfacility.ToProtoFacility(newFacility),
	}
	// 변경분이 있을 때만 동봉 — 변경 없으면 비워 두어 클라가 스킵한다.
	if trackDiff.HasChange() {
		out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)
	}
	// Updated Fleet is included ONLY when cargo changed — populated below once the
	// l2c.FFacilityBuy.Fleet proto field exists (A7 codegen).
	setFacilityRespFleet(&out.Fleet, fleet, cargoChanged)

	c.JSON(http.StatusOK, out)
}
