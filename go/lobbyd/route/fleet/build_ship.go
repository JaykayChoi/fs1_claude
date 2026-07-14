package fleet

import (
	"net/http"

	"fs1/cms"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfleet"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"

	"github.com/gin-gonic/gin"
)

// handleBuildShip implements POST /fleet/buildShip {ship_no}. It starts one ship build:
// validate the ship exists, the shipyard is idle, its level meets the ship's
// ShipyardLevelLimit, and the user can afford the materials; then deduct the materials
// and stamp the build slot + start time — all in ONE transaction.
//
// Idle is gated on shipyard.BuildingShipNo == 0 (never a timestamp). Material shortfall
// reuses CodeInsufficientItem via witem.ValidateOptionalDiff (no material-specific code),
// mirroring crew/hire.go. No trackDiff — a material deduct is not a GetItem acquisition.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalShipyardBackend.cs#BuildShipAsync — change both sides
func handleBuildShip(c *gin.Context) {
	packet := &c2l.FFleetBuildShip{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	// Lazy-load the shipyard so buildShip works without a prior /fleet/status
	// (mirrors handleAssignCrew's lazy ship-load).
	if s.Store().Shipyard == nil {
		loadedSy, err := wdb.LoadShipyard(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeFleetLoadFailed, err)
			return
		}
		s.Store().Shipyard = loadedSy
	}
	shipyard := s.Store().Shipyard

	shipRow, ok := cms.Ship[packet.ShipNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// One build at a time — a non-zero slot means a build is already in progress.
	if shipyard.BuildingShipNo != 0 {
		rtutil.JsonSerr(c, serr.CodeShipyardBusy)
		return
	}

	// Shipyard must be high enough level to build this ship.
	if shipRow.ShipyardLevelLimit > shipyard.Level {
		rtutil.JsonSerr(c, serr.CodeShipyardLevelTooLow)
		return
	}

	// Consume materials itemstore-FIRST, drawing any shortfall from the FirstFleet's 선창
	// (cargo) when docked at the homestead — the SAME cargo-fallback door facility/buy uses,
	// so a material absent from the itemstore but present in docked cargo is now valid (the
	// bug fix: build-ship previously charged the itemstore ONLY). FoldMaterialNeeds folds the
	// parallel (MaterialItemNos, MaterialItemAmounts) arrays into per-ItemNo totals; every
	// cms.Ship row has equal-length material arrays (asserted by TestShipMaterialArraysEqualLength),
	// so the default-missing-amount=1 rule never fires here — it is a guard, not a live path.
	// A Money material (골드) is never in cargo, so its cargoAvail is 0 and it stays
	// itemstore-only, byte-identical to before.
	needByNo := witem.FoldMaterialNeeds(shipRow.MaterialItemNos, shipRow.MaterialItemAmounts)
	itemDiff, newCargo, cargoChanged := witem.ConsumeWithCargoFallback(s.Store(), needByNo)

	// Validate the inventory part with ValidateOptionalDiff (NOT ValidateDiff): when the 선창
	// cargo covered the ENTIRE cost, itemDiff is empty yet the consume is valid — ValidateDiff
	// would reject that empty diff. ValidateOptionalDiff still runs the storage gate and the
	// insufficiency path (a true itemstore+cargo shortfall is marked InsufficientItems), so a
	// real shortfall is still rejected with CodeInsufficientItem, mirroring facility/buy.
	if len(shipRow.MaterialItemNos) > 0 {
		if err := witem.ValidateOptionalDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}
	}

	now := nowFn()

	// FirstFleet idx for the cargo UPDATE (only used when cargoChanged). A nil fleet ⇒
	// cargoChanged is false (the helper never draws cargo without a docked fleet).
	fleet := wfleet.FirstFleet(s.Store())
	var fleetIdx cms.FDefaultFleetNo
	if fleet != nil {
		fleetIdx = fleet.Idx
	}

	// Persist: material deduct + build-slot stamp (+ the 선창 cargo tail when cargoChanged)
	// in one tx. Save from a COPY so the live model is only mutated after the commit succeeds
	// (mutate-after-commit).
	syToSave := *shipyard
	syToSave.BuildingShipNo = packet.ShipNo
	syToSave.BuildingStartTime = now
	if err := wdb.SaveBuildShip(s.UserId(), itemDiff, &syToSave,
		fleetIdx, newCargo, cargoChanged); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFleetSaveFailed, err)
		return
	}

	// Memory mirror (API flow step 5): apply the deduct to inventory, stamp the slot, and
	// mirror the cargo decrement ONLY when cargo was drawn (GO_RULE step 5).
	witem.ApplyToInventory(s, itemDiff)
	shipyard.BuildingShipNo = packet.ShipNo
	shipyard.BuildingStartTime = now
	if cargoChanged && fleet != nil {
		fleet.Cargo = newCargo
	}

	out := &l2c.FFleetBuildShip{
		Shipyard: wfleet.ToProtoShipyard(shipyard),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	// The updated Fleet rides the response ONLY when cargo changed (optional field); a
	// fleet_idx==0 (zero value) is the client's "no fleet update" sentinel (DefaultFleet No
	// is 1, never 0). Uses the build's `now` for the fleet's position/eta derivation.
	if cargoChanged && fleet != nil {
		out.Fleet = wfleet.ToProtoFleet(fleet, s.Store().Fleet.Ships, now)
	}
	c.JSON(http.StatusOK, out)
}
