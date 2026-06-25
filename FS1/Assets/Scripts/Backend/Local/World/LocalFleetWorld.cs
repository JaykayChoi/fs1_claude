#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Ocean;

namespace FS1.Backend.Local.World
{
    // SERVER-PARITY: go/lobbyd/world/wfleet/first_fleet.go#IsFleetDockedAtPort — change both sides
    // The localbackend `world/wfleet` mirror — the consolidation point for the THIN fleet-domain
    // logic the go server's `world/wfleet` package owns: FirstFleet resolution, the dock-gate
    // predicates, the rough port-distance math, and the ship-roster derive. Method names map
    // 1:1 against go `wfleet` (FirstFleet / IsFleetDockedAtPort / IsFirstFleetDockedAtHomestead
    // / RoughPortDistance / DeriveShipRosters) so the localbackend authority greps against the same
    // vocabulary as the server it mirrors (route -> world -> store).
    //
    // What stays on the ROUTE (LocalFleetBackend), NOT here — exactly as go keeps voyage math
    // in `route/fleet` + `genv/ocean_*`, never `wfleet`: the Target/Arrive/Path movement math
    // (A* path, eta, position interpolation, snap/self-repair), the SQLite transaction, the
    // per-backend mutationLock, the LoadedForSaveId freshness guard, and every
    // eventBus.Publish. This world is the pure-read / delegate layer the routes call.
    //
    // Parity-by-delegation: every method here DELEGATES to the existing shared model
    // (LocalFleetModel) / shared statics (OceanPortProximity) / the existing derive helper
    // (LocalAssignmentRebuilder) rather than re-deriving anything. Wrapping (not
    // re-implementing) keeps the localbackend behaviour byte-identical to the code it consolidates —
    // there is exactly one copy of each rule. The dock-gate in particular was DUPLICATED between
    // LocalFleetBackend (via the model) and a private LocalFacilityBackend copy; both now route
    // through this single world method.
    //
    // A DI singleton over the SHARED LocalFleetModel (the same instance the Fleet loader fills
    // and every cargo/consume path validates against). It holds no Secure* state of its own —
    // the model is the authority; this world only reads it.
    public sealed class LocalFleetWorld
    {
        private readonly LocalFleetModel fleetModel;
        private readonly ICmsProvider cms;

        // The single sanctioned derived-assignment helper (the go RebuildDerivedAssignments
        // mirror). DeriveShipRosters delegates to it: in localbackend the ship-roster derive is
        // ENTANGLED with the facility-derive inside this one rebuilder (it clears + refills
        // BOTH facility and ship views in one pass), so wfleet's DeriveShipRosters cannot be
        // split out without splitting the rebuilder. The thin pass-through here gives the go
        // name a home while the rebuilder stays the single derive authority.
        private readonly LocalAssignmentRebuilder rebuilder;

        public LocalFleetWorld(
            LocalFleetModel fleetModel, ICmsProvider cms, LocalAssignmentRebuilder rebuilder)
        {
            this.fleetModel = fleetModel;
            this.cms = cms;
            this.rebuilder = rebuilder;
        }

        // Resolve the user's FirstFleet (go wfleet.FirstFleet — `MapByIdx[DefaultFleetArr[0].No]`,
        // NOT index 0). In localbackend there is a SINGLE active fleet, which IS the FirstFleet, so this
        // returns the first loaded entry (the model's TryGetFirstEntry). Returns false when no
        // fleet is loaded — callers translate that to the session-corruption reject exactly as
        // go's MapByIdx miss. The out entry is the live Secure* model entry, never a copy.
        //
        // SERVER-PARITY: go/lobbyd/world/wfleet/first_fleet.go#FirstFleet — change both sides
        internal bool TryFirstFleet(out FleetModelEntry entry)
        {
            return fleetModel.TryGetFirstEntry(out entry);
        }

        // General dock gate (go wfleet.IsFleetDockedAtPort — reused by trade/buy + ArrivePort
        // tracking). Answers "is the FirstFleet docked at the port at (portX, portY)?" against
        // the in-memory Secure* model. Delegates to the model's IsFirstEntryDockedAtPort, which
        // routes through the SAME client FleetDockStatus.IsDockedAtPort the online TrackStore
        // mirror uses, so localbackend and online ArrivePort verdicts are identical.
        //
        // LOCALBACKEND FORMULA (deliberate divergence from the server, preserved EXACTLY): go
        // wfleet uses a rough wrap-aware 4-tile margin (FLEET_PORT_ENTER_MAX_TILES = 4.0); the
        // client / localbackend gate is the STRICTER, non-wrap-aware FleetDockStatus dock radius
        // (stationary AND squared tile distance <= Cms.DockRadius²). The stricter localbackend value
        // is intentional and is kept verbatim — it is fail-safe (the client can only
        // under-complete a quest) and must agree with the client's 선창 display.
        //
        // SERVER-PARITY: go/lobbyd/world/wfleet/first_fleet.go#IsFleetDockedAtPort — change both sides
        // SERVER-PARITY (INTENTIONAL DIVERGENCE): the localbackend gate uses the stricter client
        // FleetDockStatus dock radius (squared tile dist) instead of go's rough RoughPortDistance <= 4.0,
        // so it agrees with the client's 선창 display (detailed in the LOCALBACKEND FORMULA note above).
        public bool IsFleetDockedAtPort(int portX, int portY)
        {
            return fleetModel.IsFirstEntryDockedAtPort(portX, portY);
        }

        // Dock gate for the homestead (CMS port No.1) — go wfleet.IsFirstFleetDockedAtHomestead.
        // The localbackend gate that decides whether a facility consume may draw its shortfall from
        // the FirstFleet's 선창 (cargo). This is the localbackend authority's docking judgment
        // (LOCALBACKEND.md §4: validate against the in-memory Secure* model, never the Store).
        //
        // Moved here VERBATIM from the (now removed) private LocalFacilityBackend copy — both
        // LocalFleetBackend and LocalFacilityBackend now call this single method, eliminating the
        // duplication. PRECISE TargetPos formula (intentional divergence from the go server,
        // preserved EXACTLY): the CLIENT and this localbackend use the SAME tight condition
        // the storage popup / 선창 display use — FleetDockStatus.IsDockedAtPort: the fleet is
        // STATIONARY (leg-start == target — not mid-voyage) AND parked within the homestead
        // port's dock radius (squared tile distance <= Cms.DockRadius², via
        // OceanPortProximity.IsWithinDockRadius). The go server (wfleet.IsFirstFleetDockedAtHomestead)
        // uses a ROUGHER PosX/PosY guard (RoughPortDistance <= 4 tiles); the difference is
        // deliberate — the server is the looser authority online, while in localbackend THIS world is the
        // authority and must agree with the client's 선창 display so "선창 shown ⇒ consume can draw it".
        //
        // Reads the SECURE* FleetModelEntry positions (TargetPosX/Y and PosX/Y), NEVER the Store
        // — a docked fleet's TargetPos sits ON its dock tile, which the dock-radius check accepts;
        // the deobfuscation hops run on plaintext a scanner cannot locate. Returns false when no
        // FirstFleet is loaded or the homestead port row is absent from CMS — cargo is simply not
        // counted, leaving the itemstore-only behavior (the regression-safe default).
        //
        // SERVER-PARITY: go/lobbyd/world/wfleet/first_fleet.go#IsFirstFleetDockedAtHomestead — change both sides
        // SERVER-PARITY (INTENTIONAL DIVERGENCE): strict client FleetDockStatus (squared tile dist)
        // vs go's rough RoughPortDistance <= 4.0 — deliberate so the localbackend authority agrees with
        // the client's 선창 display (the PRECISE TargetPos formula note above).
        public bool IsFirstFleetDockedAtHomestead()
        {
            if (!fleetModel.TryGetFirstEntry(out FleetModelEntry fleet))
            {
                return false;
            }
            CmsPortRow homePort = cms.GetPort(PortNoHomestead.Value.Value);
            if (homePort == null)
            {
                return false;
            }
            // Stationary judgment against the Secure* target/pos (the mirror of FleetDockStatus:
            // a mid-voyage fleet — pos != target — is never docked). A just-arrived fleet reads
            // pos == target, so it is treated as docked.
            int posX = (int)fleet.TargetPosX;
            int posY = (int)fleet.TargetPosY;
            bool stationary = (int)fleet.PosX == posX && (int)fleet.PosY == posY;
            return stationary
                && OceanPortProximity.IsWithinDockRadius(posX, posY, homePort.PosX, homePort.PosY);
        }

        // Rough wrap-aware Euclidean tile distance from the FirstFleet's leg-start position to a
        // port marker (go wfleet.RoughPortDistance). Returns -1 when no FirstFleet is loaded.
        //
        // PARITY NOTE (why this is unused by the localbackend dock gates): go's dock gates are built
        // on RoughPortDistance <= FLEET_PORT_ENTER_MAX_TILES (4.0), but the localbackend gates above
        // deliberately use the STRICTER FleetDockStatus formula instead (see IsFleetDockedAtPort
        // / IsFirstFleetDockedAtHomestead). RoughPortDistance is exposed here for go grep-fidelity
        // and any caller that wants the raw distance scalar; it does NOT change the dock verdict.
        //
        // SERVER-PARITY: go/lobbyd/world/wfleet/first_fleet.go#RoughPortDistance — change both sides
        // SERVER-PARITY (INTENTIONAL DIVERGENCE): non-wrap-aware here (the cleaned localbackend ocean has
        // no horizontal wrap), and exposed for grep-fidelity only — the localbackend dock gates use the
        // stricter FleetDockStatus, not this scalar (the PARITY NOTE above).
        public double RoughPortDistance(int portX, int portY)
        {
            if (!fleetModel.TryGetFirstEntry(out FleetModelEntry fleet))
            {
                return -1.0;
            }
            // Leg-start position is the fleet's current pos (the leg origin); the localbackend model
            // wraps it in SecureInt (implicit -> int). Plain (non-wrap-aware) Euclidean distance
            // matches the localbackend single-component cleaned tilemap (no horizontal wrap in the
            // localbackend ocean), so the wrap term go applies is a no-op here.
            int dx = (int)fleet.PosX - portX;
            int dy = (int)fleet.PosY - portY;
            return System.Math.Sqrt((double)dx * dx + (double)dy * dy);
        }

        // Rebuild each ship's roster from the SHIP-type crews, ordered by ship_cabin_idx ASC
        // (cabin 1 = captain) — go wfleet.DeriveShipRosters. DELEGATES to LocalAssignmentRebuilder:
        // in localbackend the ship-roster derive is entangled with the facility-derive in that single
        // helper (it rebuilds BOTH views in one pass and force-loads the crew model if needed),
        // so this is a thin pass-through rather than a split (US-003 owns the facility-derive side).
        // EnsureRebuiltAsync is the force-load-then-rebuild entry point the status emissions use.
        //
        // No SERVER-PARITY anchor here: this delegates to LocalAssignmentRebuilder (the
        // wfleet/assignment.go#DeriveShipRosters twin, owned by the crew/assignment group), so the
        // parity pair lives on LocalAssignmentRebuilder, not on this thin pass-through.
        public UniTask DeriveShipRostersAsync()
        {
            return rebuilder.EnsureRebuiltAsync();
        }
    }
}
#endif
