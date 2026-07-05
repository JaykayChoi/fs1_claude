package fleet

import (
	"net/http"

	"fs1/cms"
	"fs1/lobbyd/genv"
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

	// Build the material-deduct diff (mirror crew/hire.go's consume): each material
	// no × amount is consumed from the itemstore. An insufficient material rejects with
	// CodeInsufficientItem via witem.ValidateOptionalDiff below.
	itemDiff := genv.NewItemDiff()
	for i, matNo := range shipRow.MaterialItemNos {
		amount := 0
		if i < len(shipRow.MaterialItemAmounts) {
			amount = int(shipRow.MaterialItemAmounts[i])
		}
		if matNo == 0 || amount <= 0 {
			continue
		}
		stack := witem.GetStackable(s.Store().Inven, matNo)
		if stack == nil || witem.CountByNo(s.Store().Inven, matNo) < amount {
			rtutil.JsonSerr(c, serr.CodeInsufficientItem)
			return
		}
		witem.ConsumeStackItemToDiff(stack, amount, itemDiff)
	}
	if err := witem.ValidateOptionalDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	now := nowFn()

	// Persist: material deduct + build-slot stamp in one tx. Save from a COPY so the
	// live model is only mutated after the commit succeeds (mutate-after-commit).
	syToSave := *shipyard
	syToSave.BuildingShipNo = packet.ShipNo
	syToSave.BuildingStartTime = now
	if err := wdb.SaveBuildShip(s.UserId(), itemDiff, &syToSave); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFleetSaveFailed, err)
		return
	}

	// Memory mirror (API flow step 5): apply the deduct to inventory, stamp the slot.
	witem.ApplyToInventory(s, itemDiff)
	shipyard.BuildingShipNo = packet.ShipNo
	shipyard.BuildingStartTime = now

	out := &l2c.FFleetBuildShip{
		Shipyard: wfleet.ToProtoShipyard(shipyard),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	c.JSON(http.StatusOK, out)
}
