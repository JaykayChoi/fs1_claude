// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFacilityBackend.cs#LocalFacilityBackend — change both sides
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

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFacilityBackend.cs#BuyAsync — change both sides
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

	// Buy-place combine (B2): the request may carry a target placement (PosX/PosY/Direction)
	// and a State of Inventory(0) or Placed(1). State=Placed INSERTs the new facility row
	// ALREADY Placed at (x,y,dir) in this buy tx — no separate facility/move. State=Inventory
	// (the default, and every legacy FacilityNo-only caller via Go zero-values) buys to the
	// inventory at origin exactly as before. Validate ONLY the cheat-relevant RANGE the
	// authority owns: State ∈ {Inventory,Placed} and Direction ∈ {0,1} (mirror handleMove's
	// direction check, facility.go). NO placement/passability/owned-area validation — that is
	// a CLIENT-side pre-check (posture 3a): a blocked placement never reaches here. A bad
	// range is a malformed request → InvalidParam (NOT InvalidState, which is reserved for
	// genuine session/state-load failures). The placement is threaded onto the grant action
	// AFTER IncItemGroupToDiff (below), so the shared pipeline mints the row Placed.
	placeState := cms.EFacilityState(packet.State)
	if placeState != cms.FacilityStateInventory && placeState != cms.FacilityStatePlaced {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	if packet.Direction != 0 && packet.Direction != 1 {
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

	// Grant the facility through the COMMON item pipeline instead of a bespoke
	// genv.FFacilityItem + Store().Facility.Add. The facility's backing item
	// (facilityRow.ItemNoRow) is folded into the SAME itemDiff that already holds the
	// consumed materials, so finalizeItemActionInc mints the facility_id ONCE (the
	// single id source for DB row + memory store + response), saveFacilitiesBatch
	// creates the facility row (via saveInventoryBatch → saveFacilitiesBatch), and
	// ApplyToInventory routes it into Store().Facility (applyFacilityInc) — no
	// per-route entity creation. The chosen packet.FacilityNo is carried on the action
	// (NOT trusting facilityRow.ItemNoRow.FacilityNo[0]) so a multi-facility item buys
	// the facility the player actually picked.
	//
	// Order matters: materials are already in itemDiff above; the facility Inc is added
	// AFTER them so ValidateOptionalDiff (run above on the inventory part) and the cap
	// precheck (run above on the facility owned-count) both saw the intended state. The
	// early CanIncItemAmount precheck (above) is KEPT for a clear early error; finalize's
	// type-aware cap agrees with it.
	witem.IncItemGroupToDiff(s, &genv.FItem{Row: facilityRow.ItemNoRow, Amount: 1, FacilityNo: packet.FacilityNo}, itemDiff)

	// Buy-place (B2): stamp the requested placement onto the facility grant action so the
	// shared pipeline (saveFacilitiesBatch INSERT + applyFacilityInc store) mints the row
	// already Placed at (x,y,dir). A no-op for State=Inventory (the action keeps its zero
	// placement, so the row is born in the inventory at origin — the legacy buy behavior).
	witem.SetFacilityPlacement(itemDiff, placeState, packet.PosX, packet.PosY, packet.Direction)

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

	if err := wdb.SaveFacilityBuy(s.UserId(), itemDiff, trackDiff,
		fleetIdx, newCargo, cargoChanged); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFacilitySaveFailed, err)
		return
	}

	// ApplyToInventory routes the facility-type IncStack into Store().Facility (via
	// applyFacilityInc) — the explicit .Add is gone (it would double-add the facility).
	witem.ApplyToInventory(s, itemDiff)
	wtrack.ApplyTrackDiff(s, trackDiff)
	// Mirror the cargo decrement to memory only when cargo was drawn (GO_RULE step 5).
	if cargoChanged && fleet != nil {
		fleet.Cargo = newCargo
	}

	// The created facility instance is read back from the diff (FacilitiesFromDiff
	// reads the AppliedFacilities recorded by applyFacilityInc) — the SAME instance
	// the pipeline persisted and cached, so its facility_id matches DB and memory.
	// A valid buy always produces exactly one; guard defensively (a 0-length result
	// would mean the pipeline silently dropped the grant — e.g. a misconfigured
	// facility item with no FacilityNo mapping) rather than nil-deref on created[0].
	// CodeFacilitySaveFailed reads as a DB-save failure, but the only reachable cause
	// here is that CMS misconfiguration (the buy validated + the tx committed) — it is a
	// deliberate surrogate code, unreachable with valid CMS data.
	created := witem.FacilitiesFromDiff(itemDiff)
	if len(created) == 0 {
		rtutil.JsonSerr(c, serr.CodeFacilitySaveFailed)
		return
	}

	out := &l2c.FFacilityBuy{
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
		Facility: wfacility.ToProtoFacility(created[0]),
	}
	// 변경분이 있을 때만 동봉 — 변경 없으면 비워 두어 클라가 스킵한다.
	if trackDiff.HasChange() {
		out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)
	}
	// Updated Fleet is included ONLY when cargo changed — populated below once the
	// l2c.FFacilityBuy.Fleet proto field exists (A7 codegen).
	setFacilityRespFleet(&out.Fleet, fleet, firstFleetShips(s.Store()), cargoChanged)

	c.JSON(http.StatusOK, out)
}
