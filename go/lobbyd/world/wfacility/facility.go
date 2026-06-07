package wfacility

import (
	"fs1/cms"
	"fs1/common/sqflake"
	"fs1/lobbyd/gconf"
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
func InitialOpt(row *cms.FFacilityRow) string {
	if row != nil && row.FacilityType == cms.FacilityTypeStorage {
		return `{"level":1}`
	}
	return "{}"
}
