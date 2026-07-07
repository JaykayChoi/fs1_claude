package fleet

import (
	"net/http"

	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wcrew"
	"fs1/lobbyd/world/wfleet"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"

	"github.com/gin-gonic/gin"
)

// fleetMaxSlots is the number of ship slots a fleet exposes (1함대 grid = 10).
const fleetMaxSlots = 10

// fleetSlotUnlockLevels[i] is the captain (user) level that unlocks fleet slot (i+2).
// Slot 1 is always open, so this 9-entry table covers slots 2..10. Hardcoded by design —
// there is no CMS row for it yet. A ship joining a fleet takes the next free slot; that
// slot's required level gates the move.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFleetBackend.cs#FleetSlotUnlockLevels
// — the C# copy MUST match value-for-value; there is no single cross-language source (go and
// C# cannot share a literal), so the two copies are kept in sync by this reciprocal comment.
var fleetSlotUnlockLevels = [9]int32{5, 10, 15, 20, 25, 30, 35, 40, 45}

// unlockedFleetSlotCount returns how many of a fleet's slots are open at the user's level:
// slot 1 always, plus one per fleetSlotUnlockLevels threshold the user meets.
func unlockedFleetSlotCount(inven *genv.FInven) int {
	count := 1
	for _, lv := range fleetSlotUnlockLevels {
		if witem.MeetsUserLevel(inven, lv) {
			count++
		}
	}
	return count
}

// handleChangeFleet implements POST /fleet/changeFleet {fleet_idx, ship_id, crew_nos[]}.
// It moves a ship between the dock (fleet_idx=0) and a fleet (fleet_idx>=1):
//
//   - dock→fleet (fleet_idx>=1): requires crew_nos>=1 and an unlocked target slot; assigns
//     that roster AND sets fleet_idx.
//   - fleet→dock (fleet_idx==0): clears the ship's roster (crew_nos ignored) AND sets
//     fleet_idx=0.
//
// The ship's fleet_idx change and the crew-roster changes commit in ONE transaction
// (wdb.SaveChangeFleet) so the "fleet_idx>=1 ⇒ >=1 crew" invariant is never half-applied.
// Roster validation/diff is shared with handleAssignCrew via buildRosterChanges.
//
// NOTE — assignCrew stays the unguarded crew backdoor (it has no fleet_idx check), so ALL
// client fleet-ship roster edits MUST route through changeFleet to keep the invariant. The
// client also guards empty-crew, slot-lock, and cross-ship crew steal, so reaching those
// rejects here means a crafted request → serr.CodeInvalidParam (schema-level, matching
// handleAssignCrew's roster rejects).
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFleetBackend.cs#ChangeFleetAsync — change both sides
func handleChangeFleet(c *gin.Context) {
	packet := &c2l.FFleetChangeFleet{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	// Ships ride the fleet store — lazy-load so changeFleet works without a prior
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
	crew := s.Store().Crew
	ship := fleet.Ships

	target, ok := ship.MapById[packet.ShipId]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	fleetIdx := int32(packet.FleetIdx)

	// The in-fleet formation position the ship takes. Dock ships (fleet_idx 0) always sit
	// at position 0; a fleet join uses the client-sent slot index (validated below).
	formationIdx := int32(0)

	// The roster to write. Joining a fleet uses the requested roster; moving to the dock
	// clears it (nil → buildRosterChanges unassigns the whole current roster).
	rosterNos := packet.CrewNos
	if fleetIdx == 0 {
		rosterNos = nil
	} else {
		// dock→fleet: at least one crew is mandatory (the invariant).
		if len(packet.CrewNos) == 0 {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
		formationIdx = packet.FleetFormationIdx
		// Slot-lock: fleet_formation_idx IS the 1-based slot number (slot 1 = formation 1, matching
		// the CMS DefaultShip seed). The target slot must be an UNLOCKED slot in range [1,
		// unlockedSlotCount]. The client only ever offers the lowest empty unlocked slot; this covers
		// a crafted/race request. A no-free-slot rejection is player-actionable, so it uses the
		// specific handle:toast CodeFleetSlotLocked — NOT CodeInvalidParam (handle:close), which would
		// force-quit the online client on an ordinary compose. localbackend mirrors the same code.
		if formationIdx < 1 || int(formationIdx) > fleetMaxSlots ||
			int(formationIdx) > unlockedFleetSlotCount(s.Store().Inven) {
			rtutil.JsonSerr(c, serr.CodeFleetSlotLocked)
			return
		}
		// No two ships in the same fleet may share a formation slot (would collide in the grid).
		for _, sh := range ship.MapById {
			if sh.Id != target.Id && sh.FleetIdx == fleetIdx && sh.FleetFormationIdx == formationIdx {
				rtutil.JsonSerr(c, serr.CodeInvalidParam)
				return
			}
		}
	}

	changes, _, affectedCrews, ok := buildRosterChanges(target, rosterNos, crew, ship)
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// Persist the fleet move (fleet_idx + formation position) + roster changes in ONE transaction.
	if err := wdb.SaveChangeFleet(s.UserId(), target.Id, packet.FleetIdx, formationIdx, changes); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFleetSaveFailed, err)
		return
	}

	// Memory mirror (API flow step 5): apply crew changes, set the ship's fleet_idx +
	// formation position, then re-derive rosters for the response.
	for _, ch := range changes {
		if item, ok := crew.Map[ch.No]; ok {
			item.AssignedId = ch.AssignedId
			item.ShipCabinIdx = ch.ShipCabinIdx
		}
	}
	target.FleetIdx = fleetIdx
	target.FleetFormationIdx = formationIdx
	wfleet.DeriveShipRosters(s.Store().Fleet, s.Store().Crew)

	// Response carries the moved ship + every crew whose assignment changed. Other ships
	// whose rosters shifted (a crew pulled off them) are re-derived client-side from the
	// crews[] array, so a single ship object suffices per the spec contract.
	out := &l2c.FFleetChangeFleet{
		Ship:  wfleet.ToProtoShip(target),
		Crews: make([]co.FCrew, 0, len(affectedCrews)),
	}
	for _, item := range affectedCrews {
		out.Crews = append(out.Crews, wcrew.ToProtoCrew(item))
	}

	c.JSON(http.StatusOK, out)
}
