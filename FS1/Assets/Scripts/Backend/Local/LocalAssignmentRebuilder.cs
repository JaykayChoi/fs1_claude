#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using UnityEngine;

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/world/wfacility/assignment.go#DeriveAssignedCrew — change both sides
    // SERVER-PARITY: go/lobbyd/world/wfleet/assignment.go#DeriveShipRosters — change both sides
    // The SINGLE sanctioned way to populate the derived crew-assignment views in localbackend —
    // the localbackend consolidation of go's two derive helpers wfacility.DeriveAssignedCrew +
    // wfleet.DeriveShipRosters (there is no single go wdb function — those live in the world layer).
    // crews.assigned_id (+ ship_cabin_idx)
    // is the only persisted assignment state; FacilityModelEntry.AssignedCrewNo and
    // ShipModelEntry.AssignedCrewNos are memory-only views rebuilt from the crew model and
    // NEVER written to the DB.
    //
    // Contract (identical to the go helper — do not weaken):
    //   - FORCE-LOADS the crew model if it is not loaded for the active save. The crew loader
    //     now runs FIRST in the sweep (ILocalStatusLoader Order: crew 1, facility 2, fleet 3),
    //     so during a normal login the crew model is ALREADY loaded when the facility and fleet
    //     status emissions derive from it, and this force-load is a no-op there. The force-load
    //     is RETAINED on purpose: the contract must NOT rely on loader ordering — a direct
    //     test-runner call, a future re-emission, or an assignCrew before any status would
    //     otherwise see silently-empty derived fields, and a keep could strand a crew's
    //     assigned_id in the DB because it couldn't see which crew to clear.
    //   - Clears EVERY facility/ship derived field, then refills from the crew entries.
    //     Call sites must not hand-roll partial rebuild loops.
    //
    // Callers: LocalFacilityBackend (status emission, KeepAsync, AssignCrewAsync) and
    // LocalFleetBackend (status emission, AssignCrewAsync). Cost: O(crews + facilities +
    // ships) per call — tens of entries, negligible next to the SQLite round-trips. The
    // standing per-emission rebuild is the accepted price of single-writer correctness.
    public sealed class LocalAssignmentRebuilder
    {
        private readonly LocalBackend backend;
        private readonly ILocalCrewDatabase crewDb;
        private readonly LocalCrewModel crewModel;
        private readonly LocalFacilityModel facilityModel;
        private readonly LocalFleetModel fleetModel;
        private readonly ICmsProvider cms;

        public LocalAssignmentRebuilder(
            LocalBackend backend, ILocalCrewDatabase crewDb, LocalCrewModel crewModel,
            LocalFacilityModel facilityModel, LocalFleetModel fleetModel, ICmsProvider cms)
        {
            this.backend = backend;
            this.crewDb = crewDb;
            this.crewModel = crewModel;
            this.facilityModel = facilityModel;
            this.fleetModel = fleetModel;
            this.cms = cms;
        }

        // Force-loads the crew model if needed, then rebuilds every derived view. The
        // facility/ship models may be unloaded (stamp mismatch) — only the loaded ones
        // are rebuilt; the crew rows carry the truth either way.
        public async UniTask EnsureRebuiltAsync()
        {
            // The forced crew load (the contract's load-order guarantee). The stamp
            // check mirrors the mutation freshness guard: null = never loaded; a
            // mismatch = a model left over from a different save.
            if (crewModel.LoadedForSaveId == null ||
                crewModel.LoadedForSaveId != backend.ActiveSaveId)
            {
                List<CrewRow> rows = await crewDb.GetActiveSaveCrewRowsAsync();
                crewModel.LoadFrom(rows, backend.ActiveSaveId);
            }

            Rebuild();
        }

        // The pure in-memory rebuild (no DB access) — also called directly by the
        // assignCrew authorities right after they mutate crew entries post-commit (the
        // crew model is already loaded there, so the forced-load path is redundant).
        public void Rebuild()
        {
            // Clear pass — a crew unassigned since the last rebuild must not leave a
            // stale entity-side value behind.
            bool facilityLoaded = facilityModel.LoadedForSaveId != null &&
                facilityModel.LoadedForSaveId == backend.ActiveSaveId;
            bool shipLoaded = fleetModel.LoadedForSaveId != null &&
                fleetModel.LoadedForSaveId == backend.ActiveSaveId;

            // SERVER-PARITY: go/lobbyd/world/wfacility/assignment.go#DeriveAssignedCrew — change both sides
            // (the facility-side AssignedCrewNo clear+refill region — the go DeriveAssignedCrew twin).
            if (facilityLoaded)
            {
                foreach (FacilityModelEntry f in facilityModel.Entries)
                {
                    f.AssignedCrewNo = 0;
                }
            }
            // SERVER-PARITY: go/lobbyd/world/wfleet/assignment.go#DeriveShipRosters — change both sides
            // (the ship-side roster clear region — paired with the order pass below; the go
            // DeriveShipRosters twin).
            if (shipLoaded)
            {
                foreach (ShipModelEntry s in fleetModel.ShipEntries)
                {
                    s.AssignedCrewNos = null;
                }
            }

            // Fill pass. crew_assign_type partitions the assigned_id namespace:
            // facility-type crews point at facility_ids, ship-type crews at ship_ids
            // (the two id spaces could theoretically collide — the type disambiguates,
            // exactly as on the server).
            foreach (CrewModelEntry crew in crewModel.Entries)
            {
                if (crew.AssignedId == 0)
                {
                    continue;
                }
                CmsCrewRow row = cms.GetCrew((CrewNo)crew.No);
                if (row == null)
                {
                    // CMS row removed after the DB row was written — the assignment is
                    // unrenderable until CMS and DB are reconciled (server-parity warn).
                    Debug.LogWarning(
                        $"[AssignmentRebuilder] crew_no {crew.No} has no CMS definition; " +
                        "derived assignment skipped.");
                    continue;
                }

                if (row.CrewAssignType == ECrewAssignType.Facility)
                {
                    if (facilityLoaded &&
                        facilityModel.TryGetEntry((ulong)crew.AssignedId, out FacilityModelEntry f))
                    {
                        f.AssignedCrewNo = crew.No;
                    }
                }
                else if (row.CrewAssignType == ECrewAssignType.Ship)
                {
                    if (shipLoaded &&
                        fleetModel.TryGetShipEntry((ulong)crew.AssignedId, out ShipModelEntry s))
                    {
                        if (s.AssignedCrewNos == null)
                        {
                            s.AssignedCrewNos = new List<int>();
                        }
                        s.AssignedCrewNos.Add(crew.No);
                    }
                }
            }

            // Order pass: a ship's roster is its crews sorted by ship_cabin_idx ASC.
            // Cabins are 1-BASED (cabin 1 = captain), so after the sort the first
            // element is the captain. Index gaps (an assigned crew item was deleted)
            // are accepted — first-by-index remains captain.
            if (shipLoaded)
            {
                foreach (ShipModelEntry s in fleetModel.ShipEntries)
                {
                    if (s.AssignedCrewNos == null || s.AssignedCrewNos.Count < 2)
                    {
                        continue;
                    }
                    List<int> nos = s.AssignedCrewNos;
                    nos.Sort((a, b) =>
                    {
                        int cabinA = crewModel.TryGetEntry(a, out CrewModelEntry ea)
                            ? ea.ShipCabinIdx : 0;
                        int cabinB = crewModel.TryGetEntry(b, out CrewModelEntry eb)
                            ? eb.ShipCabinIdx : 0;
                        return cabinA.CompareTo(cabinB);
                    });
                }
            }
        }
    }
}
#endif
