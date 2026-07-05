package fleet

import (
	"net/http"
	"time"

	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfleet"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"

	"github.com/gin-gonic/gin"
)

// handleGetShip implements POST /fleet/getShip {}. It collects a finished build:
// validate something is building and its build time has elapsed, then create the ships
// row (fleet_idx = 0), clear the build slot, and advance the shipyard's exp/level — all
// in ONE transaction.
//
// The elapsed check uses nowFn() (the fleet package's test-overridable clock seam) so
// tests can backdate the build start. No trackDiff — creating a ships row is not a
// GetItem acquisition.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalShipyardBackend.cs#GetShipAsync — change both sides
func handleGetShip(c *gin.Context) {
	packet := &c2l.FFleetGetShip{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	// Lazy-load the shipyard (mirrors handleBuildShip / handleAssignCrew).
	if s.Store().Shipyard == nil {
		loadedSy, err := wdb.LoadShipyard(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeFleetLoadFailed, err)
			return
		}
		s.Store().Shipyard = loadedSy
	}
	shipyard := s.Store().Shipyard

	// Ships ride the fleet store — lazy-load so getShip works without a prior
	// /fleet/status (mirrors handleAssignCrew).
	fleet := s.Store().Fleet
	if fleet.Ships == nil {
		loadedShips, err := wdb.LoadShips(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeFleetLoadFailed, err)
			return
		}
		fleet.Ships = loadedShips
	}

	// Must have a build in progress.
	if shipyard.BuildingShipNo == 0 {
		rtutil.JsonSerr(c, serr.CodeShipNotBuilding)
		return
	}

	shipRow, ok := cms.Ship[shipyard.BuildingShipNo]
	if !ok {
		// A committed build slot with no CMS row is a data-integrity impossibility;
		// treat as invalid state rather than a recoverable rejection.
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	// Build time must have elapsed.
	now := nowFn()
	if now.Sub(shipyard.BuildingStartTime) < time.Duration(shipRow.ShipbuildingTimeSec)*time.Second {
		rtutil.JsonSerr(c, serr.CodeShipStillBuilding)
		return
	}

	// Mint the new ship (fleet_idx = 0) via the shared ship-id allocator.
	newShip := &genv.FShipItem{
		Id:       wfleet.GenShipId(),
		No:       shipyard.BuildingShipNo,
		FleetIdx: 0,
	}

	// Advance the shipyard on a COPY so the live model is only mutated after commit.
	newExp := shipyard.Exp + shipRow.ShipyardExp
	newLevel := cms.ShipyardLevelFromExp(int64(newExp))
	syToSave := *shipyard
	syToSave.Exp = newExp
	syToSave.Level = newLevel
	syToSave.BuildingShipNo = 0
	// building_start_dt intentionally left as-is (idle gates on BuildingShipNo == 0).

	if err := wdb.SaveGetShip(s.UserId(), newShip, &syToSave); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFleetSaveFailed, err)
		return
	}

	// Memory mirror (API flow step 5): advance the shipyard, add the ship, re-derive
	// rosters (empty for a fresh ship).
	shipyard.Exp = newExp
	shipyard.Level = newLevel
	shipyard.BuildingShipNo = 0
	fleet.Ships.Add(newShip)
	wfleet.DeriveShipRosters(s.Store().Fleet, s.Store().Crew)

	out := &l2c.FFleetGetShip{
		Ship:     wfleet.ToProtoShip(newShip),
		Shipyard: wfleet.ToProtoShipyard(shipyard),
	}
	c.JSON(http.StatusOK, out)
}
