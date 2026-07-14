package wtrack

import "fs1/cms"

// Main-quest "No" constants used by quest-gated server logic. The CMS MainQuest No is a
// typed int (cms.FMainQuestNo) with no enum members, so without these names every gate
// would compare against a bare magic literal. This is the server-side mirror of the client's
// FS1.Models.Application.MainQuestNos — keep the shared facts (which quests fast-travel) in
// sync across the two.
const (
	// The fleet-arrival cinematic quest (MQ1).
	MainQuestNoFleetArrival cms.FMainQuestNo = 1

	// The first-production guided quest (MQ2).
	MainQuestNoFirstProduction cms.FMainQuestNo = 2

	// The sail-to-port guided quest (MQ5) — the first guided ocean voyage. Fast-travels.
	MainQuestNoSailToPort cms.FMainQuestNo = 5

	// The return-home tutorial quest (MQ9, 정착지로 이동) — the second guided sail leg back to
	// the homestead port. Also fast-travels. Defined here so the fast-travel set reads by name.
	MainQuestNoFastTravel9 cms.FMainQuestNo = 9
)

// IsFastTravelQuest reports whether the active main quest is one of the fast-travel tutorial
// legs (MQ5/MQ9). During such a leg the fleet sails at the client's faster
// MainQuestNos.FastTravelFleetSpeed (the server keeps fleet Speed at the fleet's own
// per-fleet speed — avg member Knot × FleetSpeedPerKnot — for eta purposes), so the arrive-too-early validation in
// route/fleet.handleArrive is SKIPPED for these quests — otherwise the legitimately faster
// arrival would be rejected as CodeArriveTooEarly. The localbackend LocalFleetBackend mirrors this
// skip via the client-side MainQuestNos.IsFastTravelQuest; keep all three in sync.
func IsFastTravelQuest(mainQuestNo cms.FMainQuestNo) bool {
	return mainQuestNo == MainQuestNoSailToPort || mainQuestNo == MainQuestNoFastTravel9
}
