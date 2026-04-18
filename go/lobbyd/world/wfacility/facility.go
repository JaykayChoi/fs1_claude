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
