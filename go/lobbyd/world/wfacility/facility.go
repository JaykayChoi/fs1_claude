// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalFacilityWorld.cs#LocalFacilityWorld — change both sides
package wfacility

import (
	"fs1/cms"
	"fs1/common/sqflake"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
)

var gIdGen *sqflake.FGen

// Init sets up the sqflake id generator for facility_id. Mirrors witem.Init.
// Must be called from world.Init after gconf.SqflakeNodeId is populated.
func Init() {
	gIdGen = sqflake.NewGen(gconf.SqflakeNodeId)
}

// GenId produces a new unique facility id via sqflake.
// Mirrors witem.GenId() for items but in a dedicated facility namespace.
func GenId() cms.FFacilityId {
	return cms.FFacilityId(gIdGen.Next())
}

// InitialOpt returns the opt JSON a freshly created facility row should start
// with, given its CMS definition. Storage-type facilities track an upgrade
// level, so they start at level 1 (`{"level":1}`); every other facility type
// has no per-instance opt state and starts with an empty object (`{}`).
//
// Centralizing this here means every facility-creation site (buy today;
// level-up / cheat later) produces a consistent opt; route the result through
// genv.FFacilityItem.SetOpt so the parsed storageLevel cache stays in sync.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalFacilityWorld.cs#InitialOpt — change both sides
func InitialOpt(row *cms.FFacilityRow) string {
	if row != nil && row.FacilityType == cms.FacilityTypeStorage {
		return `{"level":1}`
	}
	return "{}"
}

// ToProtoFacilities serializes the user's whole facility collection for the wire.
func ToProtoFacilities(facility *genv.FFacility) []co.FFacility {
	result := make([]co.FFacility, 0, facility.Count())
	for _, item := range facility.MapByFacilityId {
		result = append(result, ToProtoFacility(item))
	}
	return result
}

// ToProtoFacility serializes one facility item for the wire. AssignedCrewNo is
// a DERIVED view of crews.assigned_id — callers must run
// wfacility.DeriveAssignedCrew before serializing so the field is current.
// ProducingStartTime (DB DATETIME, zero == NULL) converts to a Unix-epoch
// `_unix_sec` field per the three-layer time convention.
func ToProtoFacility(f *genv.FFacilityItem) co.FFacility {
	producingStartUnixSec := cms.FI64Id(0)
	if !f.ProducingStartTime.IsZero() {
		producingStartUnixSec = cms.FI64Id(f.ProducingStartTime.Unix())
	}
	return co.FFacility{
		Id:                    f.Id,
		No:                    f.No,
		State:                 f.State,
		PosX:                  f.PosX,
		PosY:                  f.PosY,
		Direction:             f.Direction,
		ProductionNo:          f.ProductionNo,
		ProducedProductionNo:  f.ProducedProductionNo,
		ProducedCount:         f.ProducedCount,
		ProducingStartUnixSec: producingStartUnixSec,
		AssignedCrewNo:        f.AssignedCrewNo,
		Opt:                   f.Opt,
	}
}
