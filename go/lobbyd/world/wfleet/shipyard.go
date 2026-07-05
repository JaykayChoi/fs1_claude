package wfleet

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
)

// ToProtoShipyard serializes the shipyard for the wire.
//
// F4 idle gate — BuildingStartUnixSec is emitted as 0 whenever BuildingShipNo == 0
// (idle), and ONLY when a build is in progress does it carry sy.BuildingStartTime.Unix().
// This MUST gate on BuildingShipNo, never IsZero(): building_start_dt is NOT NULL
// DEFAULT CURRENT_TIMESTAMP, so an idle row (e.g. right after getShip, which leaves the
// column at its prior value) still holds a real timestamp — an IsZero() gate would leak
// a non-zero start while idle and mismatch the localbackend (which emits 0 for an idle
// row). BuildingShipNo == 0 is the single idle truth on both runtimes.
func ToProtoShipyard(sy *genv.FShipyard) co.FShipyard {
	buildingStartUnixSec := cms.FI64Id(0)
	if sy.BuildingShipNo != 0 {
		buildingStartUnixSec = cms.FI64Id(sy.BuildingStartTime.Unix())
	}
	return co.FShipyard{
		Level:                sy.Level,
		Exp:                  sy.Exp,
		BuildingShipNo:       sy.BuildingShipNo,
		BuildingStartUnixSec: buildingStartUnixSec,
	}
}
