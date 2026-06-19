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

// setFacilityRespFleet fills a facility response's OPTIONAL Fleet field with the
// updated FirstFleet snapshot ONLY when a consume actually drew from the 선창 (cargo
// fallback) — i.e. cargoChanged. When nothing was drawn the field is left as its zero
// value, and fleet_idx==0 is the client's "no fleet update" sentinel (DefaultFleet No
// is 1, never 0). Centralized so all four facility consume handlers emit the same
// optional-Fleet shape.
func setFacilityRespFleet(dst *co.FFleet, fleet *genv.FFleetItem, cargoChanged bool) {
	if cargoChanged && fleet != nil {
		*dst = wfleet.ToProtoFleet(fleet, nowFnFacility())
	}
}
