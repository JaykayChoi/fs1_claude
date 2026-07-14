package facility

import (
	"fs1/lobbyd/genv"
	"fs1/lobbyd/world/wfleet"
	"fs1/proto/co"
	"time"
)

// nowFnFacility is the facility package's clock seam for the cargo-fallback Fleet
// snapshot embedded in responses: wfleet.ToProtoFleet needs a `now` to derive the
// fleet's expected position / eta. Tests override it for deterministic snapshots;
// production uses time.Now. Mirrors route/trade.nowFn.
var nowFnFacility = time.Now

// firstFleetShips returns the user's ship collection nil-safely. The fleet store is
// lazy-loaded: in the login status sweep facility/status runs BEFORE fleet/status, so a
// facility STATUS response is built while s.Store().Fleet is still nil. Reaching through
// s.Store().Fleet.Ships eagerly there would nil-panic. setFacilityRespFleet only reads
// ships when it actually emits a fleet (cargoChanged, which never fires on the unloaded
// status path), so a nil return here is harmless.
func firstFleetShips(store *genv.FStore) *genv.FShip {
	if store.Fleet == nil {
		return nil
	}
	return store.Fleet.Ships
}

// setFacilityRespFleet fills a facility response's OPTIONAL Fleet field with the
// updated FirstFleet snapshot ONLY when a consume actually drew from the 선창 (cargo
// fallback) — i.e. cargoChanged. When nothing was drawn the field is left as its zero
// value, and fleet_idx==0 is the client's "no fleet update" sentinel (DefaultFleet No
// is 1, never 0). Centralized so all four facility consume handlers emit the same
// optional-Fleet shape.
// `ships` is the user's ship collection (FFleet.Ships); ToProtoFleet derives the
// fleet's Speed from the members whose FleetIdx == fleet.Idx.
func setFacilityRespFleet(dst *co.FFleet, fleet *genv.FFleetItem, ships *genv.FShip, cargoChanged bool) {
	if cargoChanged && fleet != nil {
		*dst = wfleet.ToProtoFleet(fleet, ships, nowFnFacility())
	}
}
