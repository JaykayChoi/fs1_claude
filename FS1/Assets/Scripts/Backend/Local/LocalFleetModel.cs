#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Core.Ocean;
using FS1.Models;
using FS1.Network;
using Newtonsoft.Json;
using UnityEngine;

namespace FS1.Backend.Local
{
    // The Fleet domain's in-memory authoritative model — the localbackend mirror of lobbyd's
    // `genv` fleet store (LOCALBACKEND.md §3/§4). Mirrors LocalItemModel: it HOLDS the
    // cheat-relevant numerics obfuscated and EMITS the PLAIN L2C FleetStatus DTO the
    // FleetStore already ingests, so the client Store is unchanged across Dev/Release/Steam
    // (the hard rule).
    //
    // What is wrapped and why:
    //   - The 4 POSITIONS (PosX/PosY/TargetPosX/TargetPosY) are SecureInt: a fleet's map
    //     coordinates are exactly what a RAM scanner would hunt for, so they are the
    //     model's cheat-relevant numerics (the same role item AMOUNT plays in LocalItemModel).
    //   - FleetIdx is PLAIN: it is the fleet identity/index, not an economy value.
    //   - MoveStartUnixSec is a SecureLong? — the move-start timestamp. Full-parity localbackend
    //     Arrive gates on `elapsed*speed >= pathLen - tol` where `elapsed = now - moveStart`,
    //     so a RAM editor that pushes move_start far into the past would force an instant
    //     arrival; wrapping it in SecureLong puts that anti-cheat-relevant value out of a
    //     naive scan. NULL is preserved for at-rest fleets (no recorded move-start). The
    //     stored value is Unix SECONDS for the localbackend path (NOT microseconds despite the
    //     `move_start_unix_sec` column name) — FleetMovementCalculator treats it as nowUnixSec.
    //
    // The Fleet movement mutations (Target/Arrive) flow through this model: TargetAsync
    // records a new leg (ApplyTarget), ArriveAsync snaps pos to target (ApplyArrive). The
    // CurrentInterpolatedPos helper reconstructs the live position from the entry via
    // FleetMovementCalculator (the same math the client renders with) so a retarget roots
    // the new leg's start at the fleet's actual current position.
    public sealed class LocalFleetModel
    {
        // The authoritative fleet entries. Mutated only through LoadFrom (full replace) and
        // the ApplyTarget/ApplyArrive mutators, so callers never see a partially-rebuilt list.
        private readonly List<FleetModelEntry> entries = new List<FleetModelEntry>();

        // The authoritative SHIP entries — ships ride the fleet domain (there is no standalone
        // ship model/backend/loader; ships ride the fleet status surface, FleetStatus.Ships).
        // Mutated only through LoadShipsFrom (full replace); the derived rosters
        // (ShipModelEntry.AssignedCrewNos) are refilled by LocalAssignmentRebuilder. All ship
        // members are Ship-prefixed (ShipEntries / LoadShipsFrom / ToShipStatusDtos / ToShipDto
        // / TryGetShipEntry) to avoid clashing with the fleet members of the same shape, and
        // they share the single LoadedForSaveId freshness stamp (both the fleet LoadFrom and
        // LoadShipsFrom run in the same LoadAndPublishAsync pass for the same save). Ship fields
        // are all PLAIN — ship_id/ship_no are identity, fleet_idx is a slot pointer (the
        // pointer/slot rationale, same as crews.assigned_id), and the roster is derived state.
        private readonly List<ShipModelEntry> shipEntries = new List<ShipModelEntry>();

        // The save id this model was last loaded for — the localbackend freshness stamp
        // (LOCALBACKEND.md G1). The Target/Arrive mutations reject InvalidState when it is
        // null (never loaded) or != backend.ActiveSaveId (a singleton model left over from a
        // different save). go has no analogue (its genv is always the live session); in localbackend
        // a DI singleton can outlive a save switch, so this is the localbackend-specific guard.
        // Mirrors LocalFacilityModel.LoadedForSaveId. SHARED with the ship entries: the
        // fleet LoadFrom and the ship LoadShipsFrom both stamp it (with the same value, in
        // the same load pass), so the model carries one freshness stamp for both surfaces.
        public SaveId? LoadedForSaveId { get; private set; }

        // Exposed read-only for LocalAssignmentRebuilder (clears + refills the derived ship
        // rosters) — internal, ShipModelEntry is an internal model-only type.
        internal IReadOnlyList<ShipModelEntry> ShipEntries => shipEntries;

        // Exposed read-only for the on-load stuck-position repair (LocalFleetBackend.LoadAndPublishAsync
        // probes each fleet's stored pos for on-land and snaps it) — internal, FleetModelEntry is an
        // internal model-only type. ApplyArrive mutates an entry's fields, never the list, so iterating
        // this while repairing is safe.
        internal IReadOnlyList<FleetModelEntry> Entries => entries;

        // Replaces the model with the active save's rows — CLEAR-THEN-LOAD, never append,
        // so a reload (e.g. switching saves) cannot leave stale entries behind (full
        // replace is the only freshness guarantee), and stamps the loaded save id for the
        // mutation freshness guard. Each entry is built via FleetRowMapper.MapToModel, which
        // sets the 4 positions through a (SecureInt)-cast from the plain row values — so no
        // Secure* field is ever left `default` (default(SecureInt) deobfuscates to a
        // plaintext 0 a scanner could lock onto).
        public void LoadFrom(IEnumerable<FleetRow> rows, SaveId? loadedForSaveId)
        {
            entries.Clear();
            foreach (FleetRow row in rows)
            {
                entries.Add(FleetRowMapper.MapToModel(row));
            }
            this.LoadedForSaveId = loadedForSaveId;
        }

        // Replaces the ship entries with the active save's rows — CLEAR-THEN-LOAD, never
        // append (full replace is the only freshness guarantee), stamping the loaded save id
        // (the SAME stamp the fleet LoadFrom sets; both run in one LoadAndPublishAsync pass for
        // one save). Rosters start null; the caller runs LocalAssignmentRebuilder before
        // emitting. The clear-then-load shape mirrors the fleet LoadFrom above.
        public void LoadShipsFrom(IEnumerable<ShipRow> rows, SaveId? loadedForSaveId)
        {
            shipEntries.Clear();
            foreach (ShipRow row in rows)
            {
                shipEntries.Add(FleetRowMapper.MapToModel(row));
            }
            this.LoadedForSaveId = loadedForSaveId;
        }

        // Appends a freshly-built ship to the authority model (the post-commit half of
        // shipyard/getShip — mutate-after-commit, so model == DB) and returns its PLAIN Ship DTO
        // for the FleetGetShip reply. A newly-built ship has an EMPTY roster (null AssignedCrewNos,
        // like a seeded ship before assignCrew), so no rebuild is needed. Exposed public so the
        // Shipyard backend (a different domain) can add the ship it minted; ships ride the fleet
        // domain, so the fleet model owns the ship entries and their DTO shape (ToShipDto).
        public Ship AddShipAndBuildDto(long shipId, int shipNo, int fleetIdx)
        {
            var entry = new ShipModelEntry
            {
                ShipId = shipId,
                ShipNo = shipNo,
                FleetIdx = fleetIdx,
                // A newly-built ship starts at dock position 0 (go getShip mints it at the dock,
                // fleet_idx 0 / formation 0; ships.fleet_formation_idx DEFAULT 0 mirrors this).
                FleetFormationIdx = 0,
                AssignedCrewNos = null,
            };
            shipEntries.Add(entry);
            return ToShipDto(entry);
        }

        // Builds the PLAIN L2C Ship list for the FleetStatus publish. The caller must have
        // run LocalAssignmentRebuilder first so every roster is current.
        //
        // The list is sorted by (fleet_idx, fleet_formation_idx, ship_id) — the localbackend
        // mirror of go wfleet.ToProtoShips' deterministic order. Without it the emit order would
        // follow the model's insertion order, which is not the front-slots-first order the fleet
        // grid renders; sorting on the persisted formation position gives the same stable order
        // both runtimes produce, so a relog never reshuffles the grid.
        public List<Ship> ToShipStatusDtos()
        {
            var sorted = new List<ShipModelEntry>(shipEntries);
            sorted.Sort(CompareShipEntries);
            var ships = new List<Ship>(sorted.Count);
            foreach (ShipModelEntry entry in sorted)
            {
                ships.Add(ToShipDto(entry));
            }
            return ships;
        }

        // Deterministic (fleet_idx, fleet_formation_idx, ship_id) comparison — the localbackend
        // twin of go wfleet.ToProtoShips' slices.SortFunc. ship_id is a large minted value, so it
        // is compared directly (a subtraction could overflow int), mirroring the go comparator.
        private static int CompareShipEntries(ShipModelEntry a, ShipModelEntry b)
        {
            if (a.FleetIdx != b.FleetIdx)
            {
                return a.FleetIdx.CompareTo(b.FleetIdx);
            }
            if (a.FleetFormationIdx != b.FleetFormationIdx)
            {
                return a.FleetFormationIdx.CompareTo(b.FleetFormationIdx);
            }
            return a.ShipId.CompareTo(b.ShipId);
        }

        // Builds the PLAIN Ship DTO for ONE entry — the single source of truth for the
        // ship-entry→DTO mapping, shared by the status publish and the FleetAssignCrew
        // response. The roster list is COPIED (a later rebuild must not mutate a DTO already
        // published) and is cabin-ordered (1-based, first = captain) by LocalAssignmentRebuilder.
        internal Ship ToShipDto(ShipModelEntry entry)
        {
            var crewNos = new List<CrewNo>(
                entry.AssignedCrewNos != null ? entry.AssignedCrewNos.Count : 0);
            if (entry.AssignedCrewNos != null)
            {
                foreach (int no in entry.AssignedCrewNos)
                {
                    crewNos.Add((CrewNo)no);
                }
            }
            return new Ship
            {
                Id = (ShipId)(ulong)entry.ShipId,
                No = (ShipNo)entry.ShipNo,
                FleetIdx = entry.FleetIdx,
                FleetFormationIdx = entry.FleetFormationIdx,
                AssignedCrewNos = crewNos,
            };
        }

        // Locates the authoritative ship entry for a ship id — LocalFleetBackend.AssignCrew's
        // existence check (a miss rejects InvalidParam, mirroring go's MapById lookup). Stored
        // as long; the caller passes the request's ShipId as ulong and the bit pattern matches
        // through the (long) cast (the FacilityModel precedent).
        internal bool TryGetShipEntry(ulong shipId, out ShipModelEntry entry)
        {
            long want = (long)shipId;
            foreach (ShipModelEntry candidate in shipEntries)
            {
                if (candidate.ShipId == want)
                {
                    entry = candidate;
                    return true;
                }
            }
            entry = null;
            return false;
        }

        // Sets a ship entry's fleet_idx AND in-fleet formation position ATOMICALLY (the post-commit
        // half of fleet/changeFleet — mutate-after-commit, so model == DB). Both are PLAIN ints
        // (slot pointers/indices, not cheat-relevant numerics — see the ShipModelEntry field
        // comments), so this is a direct assignment. The two move together to mirror go
        // handleChangeFleet's `target.FleetIdx = fleetIdx; target.FleetFormationIdx = formationIdx`.
        // The ship's crew roster is NOT touched here: the crew changes flow through
        // crewModel.ApplyAssignment + LocalAssignmentRebuilder, exactly like assignCrew (the
        // rebuilder refills every ship's derived AssignedCrewNos from the mutated crews).
        internal void ApplyShipFleetPlacement(ShipModelEntry entry, int fleetIdx, int formationIdx)
        {
            entry.FleetIdx = fleetIdx;
            entry.FleetFormationIdx = formationIdx;
        }

        // Returns the FIRST loaded fleet, or false when none is loaded. Target/Arrive carry
        // no fleet id in the IFleetBackend contract (single active fleet in localbackend), so they
        // operate on this single fleet; the backends translate a false return into the
        // not-found reject (InvalidParam), mirroring go's session-corruption MapByIdx miss.
        internal bool TryGetFirstEntry(out FleetModelEntry entry)
        {
            if (entries.Count > 0)
            {
                entry = entries[0];
                return true;
            }
            entry = null;
            return false;
        }

        // Looks up a fleet entry by its plain fleet index (the natural CMS key). Returns
        // false when no such fleet is loaded — the mutation backends translate that to the
        // not-found reject (InvalidParam), exactly as go's `fleet.MapByIdx[idx]; if !ok`.
        internal bool TryGetEntry(int fleetIdx, out FleetModelEntry entry)
        {
            foreach (FleetModelEntry e in entries)
            {
                if (e.FleetIdx == fleetIdx)
                {
                    entry = e;
                    return true;
                }
            }
            entry = null;
            return false;
        }

        // ── Fleet-derived stats (speed / cargo capacity) — CMS-driven, computed on demand ──
        //
        // Both are PURE functions of the fleet's MEMBER ships (the ShipEntries whose FleetIdx ==
        // the fleet's idx; dock ships at idx 0 are NOT counted) + CMS, with NO new DB column and NO
        // persistence — cargo/speed are DERIVED (LOCALBACKEND.md §3, cargo/speed derived). An EMPTY
        // fleet (no member ships) yields 0 for BOTH: a fleet with no ships cannot move and holds
        // nothing. The 0 is also the div-by-zero guard on the speed average. A ship whose CMS row is
        // missing contributes 0 (fail-safe — never throws). These are the AUTHORITATIVE values the
        // wire Fleet DTO carries (Speed) and the load/buy cargo gates enforce, so the client and
        // this backend never diverge. LOCKED formula shared with the go twin
        // genv/fleet.go (FShip.FleetSpeed / FleetCargoCapacity) — the genv↔Model tier is
        // INTENTIONALLY un-anchored by the SERVER-PARITY contract (LOCALBACKEND.md); the paired
        // change rides the already-anchored route twins (LocalCargoBackend↔load_cargo,
        // LocalTradeBackend↔buy, LocalFleetBackend↔route/fleet).

        // Per-fleet speed in tiles/sec = avg(member ships' CMS Knot) × FleetSpeedPerKnot
        // (0.01875). 0 when the fleet has no member ships (guards the div-by-zero on the average).
        public float FleetSpeed(int fleetIdx, ICmsProvider cms)
        {
            long knotSum = 0;
            int shipCount = 0;
            foreach (ShipModelEntry entry in shipEntries)
            {
                if (entry.FleetIdx != fleetIdx)
                {
                    continue;
                }
                shipCount++;
                CmsShipRow row = cms.GetShip((ShipNo)entry.ShipNo);
                if (row != null)
                {
                    knotSum += row.Knot;
                }
            }
            if (shipCount == 0)
            {
                return 0f;
            }
            return (knotSum / (float)shipCount) * FleetSpeedPerKnot.Value;
        }

        // Per-fleet cargo capacity = Σ member ships' CMS CargoCapacity. 0 for an empty fleet. The
        // authoritative cargo cap the load (LocalCargoBackend) and buy (LocalTradeBackend) gates
        // enforce, mirroring the go server's Σ CargoCapacity.
        public long FleetCargoCapacity(int fleetIdx, ICmsProvider cms)
        {
            long capacity = 0;
            foreach (ShipModelEntry entry in shipEntries)
            {
                if (entry.FleetIdx != fleetIdx)
                {
                    continue;
                }
                CmsShipRow row = cms.GetShip((ShipNo)entry.ShipNo);
                if (row != null)
                {
                    capacity += row.CargoCapacity;
                }
            }
            return capacity;
        }

        // Builds the PLAIN Fleet DTO for ONE entry for INTERNAL calculator feeding only —
        // the mutation backends hand FleetMovementCalculator the fleet's current model
        // state (pos/target/move_start) and reuse the exact client motion math. ETA and
        // WaypointCount stay 0 here because the calculator derives them itself; this DTO
        // must NEVER go on the wire — wire emission goes through ToWireDto, which mirrors
        // go toProtoFleet (fleet.go:496) so online and localbackend snapshots are identical.
        // MoveStartUnixSec null coalesces to 0 (an at-rest fleet) — the calculator's stationary
        // fallback already guards moveStart <= 0. Speed is the per-fleet FleetSpeed (avg Knot ×
        // FleetSpeedPerKnot; 0 for an empty fleet), needing `cms` for the member-ship Knot lookup.
        internal Fleet ToDto(FleetModelEntry entry, ICmsProvider cms)
        {
            return new Fleet
            {
                No = (DefaultFleetNo)entry.FleetIdx,
                PosX = (int)entry.PosX,
                PosY = (int)entry.PosY,
                TargetPosX = (int)entry.TargetPosX,
                TargetPosY = (int)entry.TargetPosY,
                MoveStartUnixSec = (I64Id)(entry.MoveStartUnixSec.HasValue ? (long)entry.MoveStartUnixSec.Value : 0L),
                EtaArrivalUnixSec = (I64Id)0L,
                Speed = FleetSpeed(entry.FleetIdx, cms),
                WaypointCount = 0,
                Cargos = ParseCargos(entry.Cargo),
            };
        }

        // Parses the fleet's raw JSON cargo manifest into the wire Fleet DTO Cargos list,
        // the localbackend mirror of the go server's fleets.cargo JSON. The go server serializes
        // each cargo's `item_no` as a QUOTED decimal string ("123"); Newtonsoft maps that
        // quoted form back onto the int `ItemNo` of CargoJson tolerantly, so the localbackend
        // load round-trips the go server shape. A NULL / empty / "[]" / "null" / unparseable
        // manifest yields an EMPTY list (never null) — the load/persist passthrough treats
        // "no cargo" uniformly. Unknown extra JSON keys are ignored by Newtonsoft, so a
        // go server manifest carrying future fields still parses. There is no localbackend cargo
        // mutation, so this is read-only emission only.
        private static List<FleetCargo> ParseCargos(string cargoJson)
        {
            var cargos = new List<FleetCargo>();
            if (string.IsNullOrEmpty(cargoJson)
                || cargoJson == "null" || cargoJson == "[]")
            {
                return cargos;
            }

            List<CargoJson> parsed;
            try
            {
                parsed = JsonConvert.DeserializeObject<List<CargoJson>>(cargoJson);
            }
            catch (JsonException e)
            {
                // A malformed cargo manifest must not break the FleetStatus publish — log
                // and emit no cargo (the fleet itself still loads). Mirrors the mail load's
                // tolerant attachment parse.
                Debug.LogWarning(
                    $"[LocalFleetModel] fleet cargo JSON could not be parsed " +
                    $"('{cargoJson}': {e.Message}); emitting no cargo.");
                return cargos;
            }

            if (parsed == null)
            {
                return cargos;
            }
            foreach (CargoJson c in parsed)
            {
                cargos.Add(new FleetCargo
                {
                    ItemNo = (ItemNo)c.ItemNo,
                    Amount = c.Amount,
                    AverageCost = c.AverageCost,
                });
            }
            return cargos;
        }

        // Reconstructs the fleet's CURRENT interpolated world position from its model entry,
        // delegating to the SAME FleetMovementCalculator the client renders with. TargetAsync
        // uses this to root a new leg's start at where the fleet actually IS right now (the
        // localbackend analogue of go handleTarget's `ExpectedPosition(item, now, ...)`), so a
        // mid-flight retarget does not teleport the leg origin back to the prior leg's start.
        // `nowSec` is server-aligned Unix seconds; `tilemap` is the cleaned ocean tilemap. `cms`
        // supplies the per-fleet FleetSpeed (member-ship avg Knot × FleetSpeedPerKnot) the motion
        // math interpolates with — an empty fleet's 0 speed leaves the fleet pinned in place.
        internal Vector2 CurrentInterpolatedPos(
            FleetModelEntry entry, WorldTilemapData tilemap, long nowSec, ICmsProvider cms)
        {
            Fleet dto = ToDto(entry, cms);
            FleetMovementResult result = FleetMovementCalculator.Calculate(
                dto, FleetSpeed(entry.FleetIdx, cms), tilemap, nowSec);
            return result.CurrentPos;
        }

        // ── Wire emission (go toProtoFleet parity) ─────────────────────────────────────
        //
        // Everything LocalFleetBackend publishes (FleetStatus / FleetTarget / FleetArrive
        // replies) MUST be indistinguishable from a go lobbyd response — the wire contract
        // is mode-agnostic, so eta consumers never need a "but localbackend emits 0" branch
        // (the contract bifurcation that caused the OceanButton red-dot mid-voyage bug).
        // The three helpers below mirror go 1:1:
        //   GetOrComputePath  ↔ genv.FFleetItem.GetOrComputePath (fleet.go:61)
        //   EtaArrivalUnix    ↔ genv.EtaArrivalUnix (ocean_movement.go:106)
        //   ToWireDto         ↔ toProtoFleet (route/fleet/fleet.go:496)

        // Per-leg A* cache mirror of genv.FFleetItem.GetOrComputePath. The snap is always
        // recomputed (deterministic and cheap on sea starts; caching it isn't worth the
        // extra invalidation surface); a cache hit returns the stored waypoints with zero
        // A* cost; a failed FindPath (null — unreachable goal / budget exhausted) is NOT
        // cached so the rare retry case still gets a fresh attempt; the empty-path case
        // (start == goal after snap) IS cached. Invalidation is ApplyTarget/ApplyArrive's
        // responsibility — they change Pos/Target, so a stale path would describe the
        // PRIOR leg.
        internal List<Vector2> GetOrComputePath(
            FleetModelEntry entry, WorldTilemapData tilemap, out Vector2 snappedStart)
        {
            snappedStart = new Vector2((int)entry.PosX, (int)entry.PosY);
            if (OceanPathfinder.TrySnapToNavigable(
                    snappedStart, tilemap, out Vector2 snapped,
                    OceanConstants.NavigableTileSnapToOceanSearchRadius))
            {
                snappedStart = snapped;
            }
            if (entry.CachedPath != null)
            {
                return entry.CachedPath;
            }
            List<Vector2> path = OceanPathfinder.FindPath(
                snappedStart,
                new Vector2((int)entry.TargetPosX, (int)entry.TargetPosY),
                tilemap);
            if (path != null)
            {
                entry.CachedPath = path;
            }
            return path;
        }

        // Mirror of genv.EtaArrivalUnix: the absolute Unix-seconds arrival timestamp, or 0
        // when stationary / no move-start / speed <= 0 / path unreachable ("no eta to
        // report" — the same 0 the go server emits in those cases, so 0 means the SAME
        // thing in both modes). Formula: move_start + ceil(fullPathLength / speed), where
        // the full length prepends the snapped start before measuring (ocean_movement.go:130-136)
        // — identical to FleetMovementCalculator's PathLength quantity, so client-side
        // eta-diff checks see 0 divergence in localbackend.
        internal long EtaArrivalUnix(FleetModelEntry entry, WorldTilemapData tilemap, ICmsProvider cms)
        {
            if ((int)entry.PosX == (int)entry.TargetPosX
                && (int)entry.PosY == (int)entry.TargetPosY)
            {
                return 0;
            }
            long moveStart = entry.MoveStartUnixSec.HasValue ? (long)entry.MoveStartUnixSec.Value : 0L;
            if (moveStart <= 0)
            {
                return 0;
            }
            // Per-fleet speed (avg member Knot × FleetSpeedPerKnot). An empty fleet's 0 speed means
            // "no eta to report" — the same 0 the stationary/unreachable branches emit.
            float speed = FleetSpeed(entry.FleetIdx, cms);
            if (speed <= 0f)
            {
                return 0;
            }

            List<Vector2> waypoints = GetOrComputePath(entry, tilemap, out Vector2 start);
            if (waypoints == null || waypoints.Count == 0)
            {
                return 0;
            }

            // Wrap-aware full-leg length with the start tile prepended — the go
            // OceanPathfinder.PathLength(full) sum, computed inline because the client
            // pathfinder exposes no standalone length helper.
            double pathLen = 0.0;
            Vector2 c = start;
            for (int i = 0; i < waypoints.Count; i++)
            {
                float dx = OceanCoordConverter.GetWrapAround(c.x, waypoints[i].x);
                float dy = waypoints[i].y - c.y;
                pathLen += Math.Sqrt(dx * dx + dy * dy);
                c = waypoints[i];
            }

            return moveStart + (long)Math.Ceiling(pathLen / speed);
        }

        // Builds the WIRE Fleet DTO for ONE entry — the localbackend twin of go toProtoFleet
        // (fleet.go:496-542), field-for-field:
        //   - Stationary short-circuit (pos == target, or no move-start): emits
        //     MoveStartUnixSec=0, EtaArrivalUnixSec=0, WaypointCount=0 and SKIPS the A* entirely
        //     (go's login-burst CPU defense, AC #17). Note MoveStartUnixSec is 0 on the wire
        //     even though the model/DB keep the stored value — exactly like go, whose
        //     stationary branch ignores the stored MoveStartTime.
        //   - Moving: PosX/Y carry the LEG-START (never an interpolated position — the
        //     client reconstructs the live position from leg-start + MoveStartUnixSec +
        //     elapsed), EtaArrivalUnixSec = EtaArrivalUnix (0 when unreachable), and
        //     WaypointCount = len(path) from the SAME cached A* result (a nil path emits
        //     0, which the client treats as "no count to compare against").
        //   - Speed = the per-fleet FleetSpeed (avg member-ship Knot × FleetSpeedPerKnot;
        //     0 for an empty fleet) — the same value the go server's FFleetItem.Speed()
        //     derives from the fleet's member ships, so online and localbackend snapshots match.
        //     `cms` supplies the member-ship Knot lookup.
        // `tilemap` may be null ONLY when the entry is stationary (the short-circuit never
        // touches it); a moving fleet with a null tilemap degrades to the unreachable
        // shape (eta=0, wc=0) with a warning rather than throwing.
        internal Fleet ToWireDto(FleetModelEntry entry, WorldTilemapData tilemap, ICmsProvider cms)
        {
            int posX = (int)entry.PosX;
            int posY = (int)entry.PosY;
            int targetX = (int)entry.TargetPosX;
            int targetY = (int)entry.TargetPosY;
            long moveStart = entry.MoveStartUnixSec.HasValue ? (long)entry.MoveStartUnixSec.Value : 0L;

            // Stationary short-circuit per go toProtoFleet (fleet.go:497-510).
            if ((posX == targetX && posY == targetY) || moveStart <= 0)
            {
                return new Fleet
                {
                    No = (DefaultFleetNo)entry.FleetIdx,
                    PosX = posX,
                    PosY = posY,
                    TargetPosX = targetX,
                    TargetPosY = targetY,
                    MoveStartUnixSec = (I64Id)0L,
                    EtaArrivalUnixSec = (I64Id)0L,
                    Speed = FleetSpeed(entry.FleetIdx, cms),
                    WaypointCount = 0,
                    Cargos = ParseCargos(entry.Cargo),
                };
            }

            long etaUnixSec = 0L;
            int waypointCount = 0;
            if (tilemap != null)
            {
                etaUnixSec = EtaArrivalUnix(entry, tilemap, cms);
                // Same cached A* result EtaArrivalUnix just consumed — no extra A* on this
                // read path (go fleet.go:519-526). A nil path (unreachable) yields 0.
                List<Vector2> path = GetOrComputePath(entry, tilemap, out _);
                waypointCount = path != null ? path.Count : 0;
            }
            else
            {
                Debug.LogWarning(
                    "[LocalFleetModel] ToWireDto: moving fleet with no tilemap — emitting eta=0/wc=0 (unreachable shape).");
            }

            return new Fleet
            {
                No = (DefaultFleetNo)entry.FleetIdx,
                PosX = posX,
                PosY = posY,
                TargetPosX = targetX,
                TargetPosY = targetY,
                MoveStartUnixSec = (I64Id)moveStart,
                EtaArrivalUnixSec = (I64Id)etaUnixSec,
                Speed = FleetSpeed(entry.FleetIdx, cms),
                WaypointCount = waypointCount,
                Cargos = ParseCargos(entry.Cargo),
            };
        }

        // True when any loaded fleet is mid-leg (pos != target with a recorded move-start).
        // LoadAndPublishAsync uses this to skip the tilemap await entirely for the common
        // all-stationary save — mirroring the spirit of go's stationary short-circuit so
        // login latency never pays the cold tilemap load for fleets that don't need it.
        internal bool HasMovingEntry()
        {
            foreach (FleetModelEntry entry in entries)
            {
                bool stationary =
                    (int)entry.PosX == (int)entry.TargetPosX
                    && (int)entry.PosY == (int)entry.TargetPosY;
                long moveStart = entry.MoveStartUnixSec.HasValue ? (long)entry.MoveStartUnixSec.Value : 0L;
                if (!stationary && moveStart > 0)
                {
                    return true;
                }
            }
            return false;
        }

        // Localbackend dock judgment for the FirstFleet against an arbitrary port marker (portX/portY in
        // ocean-tile coords). Delegates to the SAME client FleetDockStatus.IsDockedAtPort the online
        // TrackStore mirror calls, so localbackend and online ArrivePort verdicts are identical. The
        // transient Fleet DTO is built from this model's Secure* positions (SecureInt -> int implicit);
        // FleetDockStatus reads ONLY PosX/PosY/TargetPosX/TargetPosY, so those four fields fully exercise
        // its stationarity + dock-radius logic. Returns false when FirstFleet is unseeded. NOTE the
        // deliberate go-server/client formula asymmetry (plan R5): this client-side gate is the STRICTER,
        // non-wrap-aware dock radius — fail-safe (the client can only under-complete a quest).
        public bool IsFirstEntryDockedAtPort(int portX, int portY)
        {
            if (!TryGetFirstEntry(out FleetModelEntry first))
            {
                return false;
            }
            Fleet dto = new Fleet
            {
                PosX = first.PosX,
                PosY = first.PosY,
                TargetPosX = first.TargetPosX,
                TargetPosY = first.TargetPosY,
            };
            return FleetDockStatus.IsDockedAtPort(dto, portX, portY);
        }

        // Builds the WIRE L2C FleetStatus fleet list — one ToWireDto per entry (the
        // toProtoFleets mirror, fleet.go:445). `tilemap` may be null when no entry is
        // moving (see ToWireDto).
        public List<Fleet> ToWireStatusDtos(WorldTilemapData tilemap, ICmsProvider cms)
        {
            var fleets = new List<Fleet>(entries.Count);
            foreach (FleetModelEntry entry in entries)
            {
                fleets.Add(ToWireDto(entry, tilemap, cms));
            }
            return fleets;
        }

        // ── Cargo (선창) access for the localbackend LocalCargoBackend ──────────────────────────
        //
        // The Cargo field on FleetModelEntry is a raw JSON passthrough for the load/wire path
        // (ParseCargos), but the cargo load/unload AUTHORITY mutates it, so these helpers give
        // the backend a parsed, mutable view that re-serializes back onto the entry. The slot
        // list is the localbackend mirror of the go server's []genv.FFleetCargo. average_cost stays
        // PLAIN here (a cargo slot is a transient manifest entry, not a persisted Secure* model
        // field — the persisted/validated authority is the items model + the fleets.cargo JSON;
        // a RAM edit of the parsed list changes nothing until it is re-serialized + committed,
        // and the cargo backend always rebuilds the list fresh from the entry before mutating).

        // Parses the entry's raw cargo JSON into a mutable list of slots (reusing the same
        // tolerant ParseCargos parse the wire path uses, then projecting to the internal slot
        // shape). NULL / empty / unparseable yields an empty list. The returned list is a fresh
        // copy — the caller mutates it freely and hands the result to SetCargoJson.
        internal List<CargoSlot> ParseCargoSlots(FleetModelEntry entry)
        {
            var slots = new List<CargoSlot>();
            foreach (FleetCargo c in ParseCargos(entry.Cargo))
            {
                slots.Add(new CargoSlot
                {
                    ItemNo = (int)c.ItemNo,
                    Amount = c.Amount,
                    AverageCost = c.AverageCost,
                });
            }
            return slots;
        }

        // Serializes a cargo slot list back to the entry's raw Cargo JSON string (the localbackend
        // mirror of genv.MarshalCargo): an empty list marshals to NULL (cargo cleared), matching
        // the column's NULL-means-empty convention and the go server's marshal. The keys are
        // snake_case ("item_no" quoted-string / "amount" / "average_cost") so the round-trip
        // matches the go server manifest shape the load path tolerantly parses. The post-commit
        // mutator (ApplyCargo) calls this; it does NOT itself decide what to persist — the
        // backend has already committed the same JSON to the DB.
        internal static string MarshalCargoSlots(List<CargoSlot> slots)
        {
            if (slots == null || slots.Count == 0)
            {
                return null;
            }
            var jsonSlots = new List<CargoJson>(slots.Count);
            foreach (CargoSlot s in slots)
            {
                jsonSlots.Add(new CargoJson
                {
                    ItemNo = s.ItemNo,
                    Amount = s.Amount,
                    AverageCost = s.AverageCost,
                });
            }
            return JsonConvert.SerializeObject(jsonSlots);
        }

        // True when the entry is mid-voyage (NOT docked) — the localbackend mirror of the go server's
        // item.isFleetMoving: a move-start is recorded AND pos != target. Only a docked
        // (stationary) fleet may load/unload cargo; a moving fleet rejects PortTooFar. Reads the
        // Secure* positions + move-start (the deobfuscation hops run on plaintext a scanner
        // cannot locate). Mirrors the stationary short-circuit in ToWireDto.
        internal bool IsMoving(FleetModelEntry entry)
        {
            long moveStart = entry.MoveStartUnixSec.HasValue ? (long)entry.MoveStartUnixSec.Value : 0L;
            bool stationary =
                (int)entry.PosX == (int)entry.TargetPosX
                && (int)entry.PosY == (int)entry.TargetPosY;
            return moveStart > 0 && !stationary;
        }

        // Applies a committed new cargo manifest to the entry (the post-commit half of a cargo
        // load/unload — mutate-after-commit, so model == DB). Re-serializes the slot list onto
        // the entry's Cargo string; the wire DTO's Cargos re-parses it on the next emit. The
        // caller invokes this only AFTER the DB tx (fleets.cargo UPDATE) succeeds.
        internal void ApplyCargo(FleetModelEntry entry, List<CargoSlot> slots)
        {
            entry.Cargo = MarshalCargoSlots(slots);
        }

        // ── Cargo fallback (선창 consume) for LocalFacilityBackend's facility-consume paths ──
        //
        // A facility material consume draws the itemstore FIRST, then any shortfall from the
        // FirstFleet's cargo (선창) — but only when the fleet is docked at the homestead (the
        // backend's docking gate). These helpers give that backend the parsed read + the
        // in-place decrement, the localbackend mirror of the go server's genv.CargoAmountByNo /
        // DecrementCargo (genv/fleet.go). They operate on the parsed CargoSlot list (the same
        // working type the cargo load/unload uses) so the consume backend folds every draw into
        // ONE slot list, marshals it once (MarshalCargoSlots), persists it in the consume tx, and
        // applies it post-commit (ApplyCargo) — exactly the load/unload discipline.

        // Returns the Amount held in the cargo slot for itemNo on this entry, or 0 when the fleet
        // carries none of that item — the localbackend mirror of genv.CargoAmountByNo. Cargo holds at
        // most one slot per ItemNo, so this is a single-slot lookup, not a sum. Reads the parsed
        // manifest (ParseCargoSlots) fresh from the entry, so it reflects the persisted cargo.
        internal long CargoAmountByNo(FleetModelEntry entry, int itemNo)
        {
            foreach (CargoSlot slot in ParseCargoSlots(entry))
            {
                if (slot.ItemNo == itemNo)
                {
                    return slot.Amount;
                }
            }
            return 0;
        }

        // Decrements `amount` units of `itemNo` from the slot list IN PLACE — the localbackend mirror
        // of genv.DecrementCargo. AverageCost is PRESERVED (a consume never reblends cost — the
        // remaining units keep their acquisition basis; only the cargo load/unload blend reblends),
        // and a slot reduced to exactly 0 is REMOVED so an emptied manifest marshals to NULL
        // (MarshalCargoSlots returns null for an empty list, matching the column's NULL-means-empty
        // convention). Returns true iff a slot was actually decremented.
        //
        // Callers must pass 0 < amount <= the slot's Amount; the combined-availability split
        // upstream (cargoPart = need - invPart, bounded by CargoAmountByNo) guarantees this. A
        // non-positive amount, a missing slot, or an over-draw leaves the list untouched and
        // returns false (fail-safe: never partial-consume past what the slot holds) — mirroring
        // the go server's DecrementCargo guard.
        internal static bool DecrementCargoSlot(List<CargoSlot> slots, int itemNo, long amount)
        {
            if (slots == null || amount <= 0)
            {
                return false;
            }
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].ItemNo != itemNo)
                {
                    continue;
                }
                if (amount > slots[i].Amount)
                {
                    return false;
                }
                long remaining = slots[i].Amount - amount;
                if (remaining > 0)
                {
                    // AverageCost preserved — only the amount changes on a consume.
                    slots[i].Amount = remaining;
                }
                else
                {
                    // Slot drained to 0 → drop it (emptied cargo marshals to NULL).
                    slots.RemoveAt(i);
                }
                return true;
            }
            return false;
        }

        // ── Cargo-slot list ops for the localbackend cargo-MOVE authorities (LocalCargoBackend +
        // LocalTradeBackend) ──────────────────────────────────────────────────────────────
        //
        // The localbackend mirrors of genv.MergeCargo / decrementCargoSlot / findCargoSlot. They
        // operate on a parsed CargoSlot list (ParseCargoSlots' output) — no model state changes
        // until ApplyCargo re-serializes the mutated list post-commit. Shared here (rather than
        // duplicated per backend) because cargo rides the fleet manifest: this model already owns
        // the sibling slot statics MarshalCargoSlots / DecrementCargoSlot and the CargoSlot type.
        // Distinct from DecrementCargoSlot above (the facility-consume draw, which is fail-safe
        // guarded and returns a bool): DecrementSlot here is the cargo-move decrement whose caller
        // has ALREADY validated sufficiency (FindSlot + Amount check), so it has no guard return.

        // Merges `addAmount` units of `itemNo` (acquired at `unitPrice`) into the slot list — an
        // existing slot's amount grows and its AverageCost re-blends (CargoCostBlend), else a new
        // slot is appended. The localbackend mirror of genv.MergeCargo. Caller guarantees addAmount > 0.
        internal static void MergeCargoSlot(
            List<CargoSlot> slots, int itemNo, long addAmount, int unitPrice)
        {
            foreach (CargoSlot s in slots)
            {
                if (s.ItemNo == itemNo)
                {
                    s.AverageCost = CargoCostBlend.Blend(s.Amount, s.AverageCost, addAmount, unitPrice);
                    s.Amount += addAmount;
                    return;
                }
            }
            slots.Add(new CargoSlot { ItemNo = itemNo, Amount = addAmount, AverageCost = unitPrice });
        }

        // Removes `amount` units of `itemNo` from its slot, dropping the slot when it reaches 0
        // (so an empty fleet marshals to NULL). AverageCost is PRESERVED on the remaining units (a
        // sale/unload never reblends cost basis). The localbackend mirror of genv.DecrementCargo /
        // decrementCargoSlot. Caller has validated the slot exists with >= amount.
        internal static void DecrementSlot(List<CargoSlot> slots, int itemNo, long amount)
        {
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].ItemNo == itemNo)
                {
                    slots[i].Amount -= amount;
                    if (slots[i].Amount <= 0)
                    {
                        slots.RemoveAt(i);
                    }
                    return;
                }
            }
        }

        // Returns the slot for itemNo, or null when the fleet holds none. Mirror of findCargoSlot.
        internal static CargoSlot FindSlot(List<CargoSlot> slots, int itemNo)
        {
            foreach (CargoSlot s in slots)
            {
                if (s.ItemNo == itemNo)
                {
                    return s;
                }
            }
            return null;
        }

        // Records a new movement leg on the entry (the localbackend mirror of go handleTarget's
        // in-memory write at fleet.go:229-233). The new leg's START position is the fleet's
        // expected position on the OLD leg (computed by the caller via CurrentInterpolatedPos
        // and rounded with Mathf.RoundToInt — bare truncation would accumulate ~0.5
        // tile/retarget inward drift, go fleet.go:213), the TARGET is the clicked goal, and
        // moveStartSec is `now` in Unix SECONDS. Each position is re-wrapped in SecureInt /
        // SecureLong so no field is left default. Mutate-after-commit: the caller invokes
        // this only AFTER the DB tx succeeds, so model == DB.
        internal void ApplyTarget(
            FleetModelEntry entry, int newPosX, int newPosY,
            int newTargetX, int newTargetY, long moveStartSec)
        {
            entry.PosX = (SecureInt)newPosX;
            entry.PosY = (SecureInt)newPosY;
            entry.TargetPosX = (SecureInt)newTargetX;
            entry.TargetPosY = (SecureInt)newTargetY;
            entry.MoveStartUnixSec = (SecureLong)moveStartSec;
            // Pos AND Target both moved — any cached A* describes the PRIOR leg
            // (go fleet.go:234 InvalidatePathCache before toProtoFleet reads it).
            entry.InvalidatePathCache();
        }

        // Records an arrival on the entry (the localbackend mirror of go handleArrive's in-memory
        // write at fleet.go:365-367). Pos becomes the arrival tile (target, or the
        // self-repair snap the caller resolved), and since pos == target the fleet is now at
        // rest. move_start is stamped to `now` (Unix SECONDS) — matching go SetFleetArrive,
        // and harmless because the stationary short-circuit (pos == target) makes the fleet
        // motionless regardless of move_start. Each value is re-wrapped so no Secure* field
        // is left default. Mutate-after-commit.
        internal void ApplyArrive(
            FleetModelEntry entry, int targetX, int targetY, long nowSec)
        {
            entry.PosX = (SecureInt)targetX;
            entry.PosY = (SecureInt)targetY;
            entry.TargetPosX = (SecureInt)targetX;
            entry.TargetPosY = (SecureInt)targetY;
            entry.MoveStartUnixSec = (SecureLong)nowSec;
            // The leg ended — the cached path is stale (go handleArrive invalidates on
            // both the normal and self-repair arrival writes).
            entry.InvalidatePathCache();
        }
    }

    // One fleet in the authoritative model. Settable plain class (not a readonly record)
    // so FleetRowMapper.MapToModel can build it field-by-field, mirroring the FleetRow POCO
    // style. `internal` (not private) because FleetRowMapper lives in a sibling file and
    // constructs it; it is not part of the public model surface.
    //
    // The 4 positions are SecureInt-wrapped (the map coordinates a RAM scanner targets) and
    // MoveStartUnixSec is a SecureLong? (the anti-cheat-relevant move-start timestamp; NULL = no
    // recorded move-start, i.e. an at-rest seeded fleet). FleetIdx is a plain int
    // (identity/index, not cheat-relevant).
    internal sealed class FleetModelEntry
    {
        public int FleetIdx { get; set; }

        public SecureInt PosX { get; set; }

        public SecureInt PosY { get; set; }

        public SecureInt TargetPosX { get; set; }

        public SecureInt TargetPosY { get; set; }

        public SecureLong? MoveStartUnixSec { get; set; }

        // The raw JSON cargo manifest string from the row (NULL/empty = no cargo). PLAIN
        // (not Secure*): there is no localbackend cargo mutation or consumer, so it is a pure
        // load/persist passthrough — a RAM edit of it changes nothing authoritative. Parsed
        // into the wire DTO Cargos by LocalFleetModel.ParseCargos at emit time.
        public string Cargo { get; set; }

        // In-memory A* cache for the current (Pos → Target) leg — the mirror of
        // genv.FFleetItem.cachedPath (fleet.go:11-33). NOT persisted (LoadFrom builds
        // entries with a null cache) and NOT Secure*-wrapped: it is derived data, fully
        // recomputable from the protected pos/target, so a RAM edit of the cache changes
        // nothing authoritative. null = "not yet computed"; an empty list = "computed and
        // start == goal"; a failed FindPath is never stored (see GetOrComputePath).
        // MUST be invalidated by every write that changes Pos or Target —
        // ApplyTarget/ApplyArrive own that, mirroring go's InvalidatePathCache contract.
        public List<Vector2> CachedPath { get; set; }

        public void InvalidatePathCache()
        {
            CachedPath = null;
        }
    }

    // One ship in the authoritative model. Ships ride the fleet domain (no standalone ship
    // model), so this lives alongside FleetModelEntry. Settable plain class; `internal`
    // because FleetRowMapper / LocalAssignmentRebuilder / LocalFleetBackend construct or
    // mutate it (sibling files, not part of the public model surface). All fields PLAIN —
    // ship_id/ship_no are identity, fleet_idx is a slot pointer, and the roster is derived.
    internal sealed class ShipModelEntry
    {
        public long ShipId { get; set; }

        public int ShipNo { get; set; }

        public int FleetIdx { get; set; }

        // FleetFormationIdx is this ship's slot position WITHIN its fleet: 0 = dock (dock ships
        // keep 0); 1..10 = the fleet slot NUMBER, front slot = 1 (NOT 0 — 0 is reserved for the
        // dock). The fleet grid renders each ship into the slot == its FleetFormationIdx.
        // PLAIN (not Secure*) — like FleetIdx it is a slot pointer/index, not an amount/cap/level
        // (the same pointer/slot rationale as crews.assigned_id). Mirror of go
        // genv.FShipItem.FleetFormationIdx (persisted in ships.fleet_formation_idx).
        public int FleetFormationIdx { get; set; }

        // DERIVED, memory-only roster: crews whose assigned_id == this ship, ordered by
        // ship_cabin_idx ASC (1-based — the first element is the captain in cabin 1).
        // Filled ONLY by LocalAssignmentRebuilder; null/empty = no crew assigned.
        public List<int> AssignedCrewNos { get; set; }
    }

    // Newtonsoft target for one element of the fleet `cargo` JSON array — the localbackend
    // mirror of the go server's fleets.cargo manifest entry. The keys are snake_case
    // (`item_no` / `amount` / `average_cost`), so each is mapped via [JsonProperty]; the
    // go server serializes `item_no` as a QUOTED decimal string ("123"), which Newtonsoft
    // parses tolerantly onto the int ItemNo. Unknown extra JSON keys are ignored
    // (Newtonsoft default), so a manifest carrying future go server fields still parses.
    // Plain settable POCO (parameterless ctor + public setters) so JsonConvert can
    // populate it. Read-only — there is no localbackend cargo write path yet.
    public sealed class CargoJson
    {
        [JsonProperty("item_no")]
        public int ItemNo { get; set; }

        [JsonProperty("amount")]
        public long Amount { get; set; }

        [JsonProperty("average_cost")]
        public int AverageCost { get; set; }
    }

    // One parsed, mutable cargo slot — the localbackend mirror of the go server's genv.FFleetCargo,
    // and the in-memory shape the LocalCargoBackend validates/mutates a fleet's cargo against
    // (load merges into it, unload decrements/drops it). Distinct from CargoJson (the
    // Newtonsoft wire/persist DTO) and FleetCargo (the L2C wire DTO): this is the backend's
    // working type. All fields PLAIN — a cargo slot is a transient manifest entry rebuilt
    // fresh from the entry's persisted JSON before every mutation, never a standalone Secure*
    // authority (the persisted authority is the items model + the fleets.cargo column).
    // `internal` — only the same-assembly cargo backend + fleet model construct/consume it.
    internal sealed class CargoSlot
    {
        public int ItemNo { get; set; }

        public long Amount { get; set; }

        public int AverageCost { get; set; }
    }
}
#endif
