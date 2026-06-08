package wcrew

import (
	"fs1/lobbyd/genv"
	"fs1/proto/co"
)

// ToProtoCrews serializes the user's whole crew collection for the wire.
func ToProtoCrews(crew *genv.FCrew) []co.FCrew {
	result := make([]co.FCrew, 0, crew.Count())
	for _, item := range crew.Map {
		result = append(result, ToProtoCrew(item))
	}
	return result
}

// ToProtoCrew serializes one crew item for the wire. ship_cabin_idx
// deliberately does NOT travel: roster order is conveyed by
// co.ship.assigned_crew_nos array order instead. assigned_id (the facility OR
// ship the crew is re-homed on; 0 = unassigned) is the single persisted
// assignment source of truth and is the only assignment field emitted.
func ToProtoCrew(item *genv.FCrewItem) co.FCrew {
	return co.FCrew{
		No:         item.No,
		AssignedId: item.AssignedId,
	}
}
