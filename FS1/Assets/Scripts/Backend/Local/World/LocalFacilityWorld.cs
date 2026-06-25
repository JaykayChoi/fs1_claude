#if FS1_INCLUDE_LOCALBACKEND
using Cysharp.Threading.Tasks;
using FS1.Cms;

namespace FS1.Backend.Local.World
{
    // SERVER-PARITY: go/lobbyd/world/wfacility/facility.go#InitialOpt — change both sides
    // The localbackend `world/wfacility` mirror — the consolidation point for the THIN facility-domain
    // logic the go server's `world/wfacility` package owns: the freshly created facility's initial
    // opt (InitialOpt) and the derived crew-assignment view (DeriveAssignedCrew). Method names map
    // 1:1 against go `wfacility` (InitialOpt / DeriveAssignedCrew) so the localbackend authority greps
    // against the same vocabulary as the server it mirrors (route -> world -> store).
    //
    // What stays on the ROUTE (LocalFacilityBackend), NOT here — exactly as go keeps the heavy
    // facility MUTATION logic in `route/facility`, never `wfacility`: Move / Buy / Keep /
    // changeProduction / addProducedCount / getProducedItems / assignCrew / LevelUpStorage, the
    // SQLite transaction, the per-backend mutationLock, the LoadedForSaveId freshness guard, the
    // 선창 (cargo) consume fallback, and every eventBus.Publish. This world is the pure-read /
    // delegate layer those routes call.
    //
    // Parity-by-delegation: every method here DELEGATES to the existing single source of the rule
    // (the shared static LocalFacilityDatabase.InitialOptFor / the existing derive helper
    // LocalAssignmentRebuilder) rather than re-deriving anything. Wrapping (not re-implementing)
    // keeps the localbackend behaviour byte-identical to the code it consolidates — there is exactly one
    // copy of each rule. The InitialOpt rule in particular MUST stay single-sourced: the L1 grant
    // router (LocalFacilityDatabase.InsertFacilityForGrant) and the New-Game seed both call the same
    // static, so this world delegates to it instead of forking a second copy.
    //
    // A DI singleton holding no state of its own — the LocalAssignmentRebuilder it delegates to is
    // the derive authority, and InitialOpt is a pure CMS-row function.
    public sealed class LocalFacilityWorld
    {
        // The single sanctioned derived-assignment helper (the go RebuildDerivedAssignments
        // mirror). DeriveAssignedCrew delegates to it: in localbackend the facility-assignment derive is
        // ENTANGLED with the ship-roster derive inside this one rebuilder (it clears + refills
        // BOTH facility and ship views in one pass), so wfacility's DeriveAssignedCrew cannot be
        // split out without splitting the rebuilder. The thin pass-through here gives the go name a
        // home while the rebuilder stays the single derive authority (the exact same delegation
        // LocalFleetWorld.DeriveShipRostersAsync uses — they target the one shared rebuilder pass).
        private readonly LocalAssignmentRebuilder rebuilder;

        public LocalFacilityWorld(LocalAssignmentRebuilder rebuilder)
        {
            this.rebuilder = rebuilder;
        }

        // The freshly created facility's initial opt — go wfacility.InitialOpt: a Storage-type
        // facility starts at {"level":1} (so its level survives a relog), every other type carries
        // no per-instance opt state ("{}"), and a null CMS row (broken FK) falls back to "{}" like
        // go's nil-row path. DELEGATES to LocalFacilityDatabase.InitialOptFor — the SINGLE source of
        // this rule, also called by the L1 grant router (InsertFacilityForGrant) and the New-Game
        // seed, so buy / grant / seed all stamp the identical opt. The buy route calls this world
        // method (item/facilityWorld.InitialOpt) so the go-named entry point owns the rule surface.
        //
        // SERVER-PARITY: go/lobbyd/world/wfacility/facility.go#InitialOpt — change both sides
        public string InitialOpt(CmsFacilityRow row)
        {
            return LocalFacilityDatabase.InitialOptFor(row);
        }

        // Rebuild each facility's AssignedCrewNo from the FACILITY-type crews (crews.assigned_id) —
        // go wfacility.DeriveAssignedCrew. DELEGATES to LocalAssignmentRebuilder: in localbackend the
        // facility-assignment derive is entangled with the ship-roster derive in that single helper
        // (it rebuilds BOTH views in one pass and force-loads the crew model if needed), so this is
        // a thin pass-through rather than a split. EnsureRebuiltAsync is the force-load-then-rebuild
        // entry point the status emissions / Keep / assignCrew use; the derived AssignedCrewNo is a
        // memory-only view, NEVER persisted (the crews rows carry the truth).
        //
        // No SERVER-PARITY anchor here: this delegates to LocalAssignmentRebuilder (the
        // wfacility/assignment.go#DeriveAssignedCrew twin, owned by the crew/assignment group), so the
        // parity pair lives on LocalAssignmentRebuilder, not on this thin pass-through.
        public UniTask DeriveAssignedCrewAsync()
        {
            return rebuilder.EnsureRebuiltAsync();
        }
    }
}
#endif
