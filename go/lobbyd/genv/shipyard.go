package genv

import (
	"fs1/cms"
	"time"
)

// FShipyard is the in-memory representation of the user's single shipyards row.
// The shipyard has its OWN level/exp curve (independent of the user level) driven by
// the ShipyardLevel CMS table, and builds one ship at a time.
type FShipyard struct {
	Level          int32
	Exp            int32
	BuildingShipNo cms.FShipNo
	// BuildingStartTime is when the in-progress build began. Its zero value is treated
	// as unused, BUT "is the shipyard idle?" is determined SOLELY by
	// BuildingShipNo == 0 — never by a timestamp check. The DB column
	// building_start_dt is NOT NULL DEFAULT CURRENT_TIMESTAMP, so an idle row still
	// carries a real timestamp (getShip deliberately leaves it at its prior value).
	// Any idle test MUST read BuildingShipNo, and any wire mapping MUST gate
	// BuildingStartUnixSec on BuildingShipNo == 0 (see wfleet.ToProtoShipyard).
	BuildingStartTime time.Time
}

// NewShipyard returns the default shipyard for a user with no shipyards row:
// level 1, no exp, nothing building.
func NewShipyard() *FShipyard {
	return &FShipyard{Level: 1}
}
