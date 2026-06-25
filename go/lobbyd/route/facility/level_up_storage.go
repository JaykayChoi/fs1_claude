// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFacilityBackend.cs#LocalFacilityBackend — change both sides
package facility

import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfacility"
	"fs1/lobbyd/world/wfleet"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleLevelUpStorage upgrades one storage facility to its next StorageLevel,
// consuming the next level's material items. Mirrors handleBuy's structure:
// read packet → session/store nil-checks → validate → consume materials →
// single DB tx → memory apply → respond.
//
// INVARIANT: every failure path returns BEFORE any DB write or memory mutation.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFacilityBackend.cs#LevelUpStorageAsync — change both sides
func handleLevelUpStorage(c *gin.Context) {
	packet := &c2l.FFacilityLevelUpStorage{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	facility := s.Store().Facility

	f, ok := facility.MapByFacilityId[packet.FacilityId]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// The facility must be a storage type. Non-storage facilities have no level
	// concept; reject as a bad request.
	facilityRow, ok := cms.Facility[f.No]
	if !ok || facilityRow.FacilityType != cms.FacilityTypeStorage {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// Determine the next level. Missing next-level row means the facility is at
	// the max level (last StorageLevel row) — generic, no hardcoded cap.
	next := f.StorageLevel() + 1
	nextRow, ok := cms.StorageLevel[cms.FStorageLevelNo(next)]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeStorageMaxLevel)
		return
	}

	// User-level unlock gate: the next level's UnlockLevel must be met. User
	// level is derived from cumulative Exp = the amount of the Exp vault item
	// (cms.ExpItemNo, resolved by ItemType==Exp at CMS load). When no Exp item is
	// defined (ItemNoInvalid) the gate is skipped — there is no Exp to gate on.
	if !cms.ExpItemNo.IsInvalid() {
		totalExp := int64(0)
		if expGroup, ok := s.Store().Inven.MapByItemNo[cms.ExpItemNo]; ok {
			totalExp = int64(expGroup.GetAmount())
		}
		if cms.UserLevelFromExp(totalExp) < nextRow.UnlockLevel {
			rtutil.JsonSerr(c, serr.CodeStorageUnlockRequired)
			return
		}
	}

	// Consume the next level's material items itemstore-first, drawing any shortfall
	// from the FirstFleet's 선창 (cargo) when docked at the homestead (cargo fallback).
	// Same shape as handleBuy but over nextRow.MaterialItemNos / MaterialItemAmounts.
	needByNo := witem.FoldMaterialNeeds(nextRow.MaterialItemNos, nextRow.MaterialItemAmounts)
	itemDiff, newCargo, cargoChanged := witem.ConsumeWithCargoFallback(s.Store(), needByNo)

	// ValidateOptionalDiff (NOT ValidateDiff): when the 선창 cargo covered the ENTIRE cost
	// (invPart==0), itemDiff is empty yet valid — ValidateDiff would reject it as
	// CodeUnavailable. ValidateOptionalDiff keeps the storage gate + insufficiency path.
	if len(nextRow.MaterialItemNos) > 0 {
		if err := witem.ValidateOptionalDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}
	}

	// Build the new opt blob with the same `{"level":N}` shape wfacility.InitialOpt
	// produces, so SetOpt's parsed storageLevel cache stays consistent.
	newOpt := fmt.Sprintf(`{"level":%d}`, next)

	// FirstFleet idx for the cargo UPDATE (only used when cargoChanged).
	fleet := wfleet.FirstFleet(s.Store())
	var fleetIdx cms.FDefaultFleetNo
	if fleet != nil {
		fleetIdx = fleet.Idx
	}

	// One transaction: items consume first, then this facility's opt UPDATE, then the
	// optional fleets cargo UPDATE (lock order items(8) → facilities(11) → fleets(14)).
	// See wdb.SaveStorageLevelUp.
	if err := wdb.SaveStorageLevelUp(s.UserId(), f.Id, newOpt, itemDiff,
		fleetIdx, newCargo, cargoChanged); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFacilitySaveFailed, err)
		return
	}

	// Memory apply ONLY after tx success. No wtrack.AccumulateGetItems here —
	// this path only spends materials; the GetItem hook is for acquisitions.
	witem.ApplyToInventory(s, itemDiff)
	f.SetOpt(newOpt)
	if cargoChanged && fleet != nil {
		fleet.Cargo = newCargo
	}

	out := &l2c.FFacilityLevelUpStorage{
		// ItemDiffToProtoItems requires Applied state and flips it to Packetized,
		// so it must run AFTER ApplyToInventory (mirrors handleBuy ordering).
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
		Facility: wfacility.ToProtoFacility(f),
	}
	setFacilityRespFleet(&out.Fleet, fleet, cargoChanged)
	c.JSON(http.StatusOK, out)
}
