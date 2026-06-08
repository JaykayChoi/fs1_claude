package wdb

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"sort"
)

// RebuildDerivedAssignments is the SINGLE sanctioned way to populate the
// derived crew-assignment views: FFacilityItem.AssignedCrewNo and
// FShipItem.AssignedCrewNos. crews.assigned_id (+ ship_cabin_idx) is the only
// persisted assignment state; the entity-side fields are memory-only views
// rebuilt from the crew map and are NEVER written to DB.
//
// Contract (do not weaken):
//   - Force-loads the crew store if it is nil. /facility/status and
//     /fleet/status can run before /crew/status ever did — without the forced
//     load their derived fields would silently emit empty, and facility keep
//     could strand a crews.assigned_id in DB because it couldn't see which
//     crew to clear.
//   - Clears EVERY facility/ship derived field present in the store, then
//     refills from the crew map. Call sites must not hand-roll partial
//     rebuild loops — a new emission site that goes through this helper
//     cannot forget the crew load.
//
// Callers: facility status, fleet status, facility keep, and both assignCrew
// handlers (after mutating crew items in memory, a re-call refreshes every
// affected entity view).
//
// Facility/Ship stores may be nil (not yet loaded) — only the loaded ones are
// rebuilt; the crew rows carry the truth either way.
//
// Cost: O(crews + facilities + ships) per call — tens of entries; negligible
// against the API's DB round-trips. This standing per-emission rebuild is the
// accepted price of single-writer correctness (see plan ADR).
func RebuildDerivedAssignments(userId cms.FUserId, store *genv.FStore) error {
	if store.Crew == nil {
		loaded, err := LoadCrew(userId)
		if err != nil {
			return err
		}
		store.Crew = loaded
	}

	// Clear pass — a crew unassigned since the last rebuild must not leave a
	// stale entity-side value behind.
	if store.Facility != nil {
		for _, f := range store.Facility.MapByFacilityId {
			f.AssignedCrewNo = cms.FCrewNo(0)
		}
	}
	if store.Fleet != nil && store.Fleet.Ships != nil {
		for _, s := range store.Fleet.Ships.MapById {
			s.AssignedCrewNos = nil
		}
	}

	// Fill pass. crew_assign_type partitions the assigned_id namespace:
	// facility-type crews point at facility_ids, ship-type crews at ship_ids
	// (the two id spaces could theoretically collide — the type is what
	// disambiguates).
	for _, item := range store.Crew.Map {
		if item.AssignedId == 0 {
			continue
		}
		row, ok := cms.Crew[item.No]
		if !ok {
			// CMS row removed after the DB row was written. Skip — the
			// assignment is unrenderable until CMS and DB are reconciled.
			zapper.Warn("Crew row has no CMS definition — derived assignment skipped",
				"UserId", int(userId), "CrewNo", int(item.No))
			continue
		}
		switch row.CrewAssignType {
		case cms.CrewAssignTypeFacility:
			if store.Facility == nil {
				continue
			}
			if f, ok := store.Facility.MapByFacilityId[cms.FFacilityId(item.AssignedId)]; ok {
				f.AssignedCrewNo = item.No
			}
		case cms.CrewAssignTypeShip:
			if store.Fleet == nil || store.Fleet.Ships == nil {
				continue
			}
			if s, ok := store.Fleet.Ships.MapById[cms.FShipId(item.AssignedId)]; ok {
				s.AssignedCrewNos = append(s.AssignedCrewNos, item.No)
			}
		}
	}

	// Order pass: a ship's roster is its crews sorted by ship_cabin_idx ASC.
	// Cabins are 1-BASED (cabin 1 = captain), so after the sort the first
	// element is the captain. Index gaps (an assigned crew item was deleted)
	// are accepted — first-by-index remains captain.
	if store.Fleet != nil && store.Fleet.Ships != nil {
		for _, s := range store.Fleet.Ships.MapById {
			if len(s.AssignedCrewNos) < 2 {
				continue
			}
			nos := s.AssignedCrewNos
			sort.Slice(nos, func(i, j int) bool {
				return store.Crew.Map[nos[i]].ShipCabinIdx < store.Crew.Map[nos[j]].ShipCabinIdx
			})
		}
	}

	return nil
}
