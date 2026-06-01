#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Core.Ocean;
using FS1.Network;
using UnityEngine;

namespace FS1.Backend.Local
{
    // The Fleet domain's in-memory authoritative model — the offline mirror of lobbyd's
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
    //   - MoveStartUs is a SecureLong? — the move-start timestamp. Full-parity offline
    //     Arrive gates on `elapsed*speed >= pathLen - tol` where `elapsed = now - moveStart`,
    //     so a RAM editor that pushes move_start far into the past would force an instant
    //     arrival; wrapping it in SecureLong puts that anti-cheat-relevant value out of a
    //     naive scan. NULL is preserved for at-rest fleets (no recorded move-start). The
    //     stored value is Unix SECONDS for the offline path (NOT microseconds despite the
    //     `move_start_us` column name) — FleetMovementCalculator treats it as nowUnixSec.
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

        // The save id this model was last loaded for — the offline freshness stamp
        // (LOCALBACKEND.md G1). The Target/Arrive mutations reject InvalidState when it is
        // null (never loaded) or != backend.ActiveSaveId (a singleton model left over from a
        // different save). go has no analogue (its genv is always the live session); offline
        // a DI singleton can outlive a save switch, so this is the offline-specific guard.
        // Mirrors LocalFacilityModel.LoadedForSaveId.
        public SaveId? LoadedForSaveId { get; private set; }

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

        // Returns the FIRST loaded fleet, or false when none is loaded. Target/Arrive carry
        // no fleet id in the IFleetBackend contract (single active fleet offline), so they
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

        // Builds the PLAIN L2C Fleet DTO for ONE entry, so the mutation backends can hand
        // FleetMovementCalculator the fleet's current model state (pos/target/move_start)
        // and reuse the exact client motion math. The DTO is the same shape ToStatusDtos
        // emits for one fleet; ETA/WaypointCount are 0 because the calculator recomputes
        // them from pos/target/move_start. MoveStartUs null coalesces to 0 (an at-rest
        // fleet) — the calculator's stationary fallback already guards moveStart <= 0.
        internal Fleet ToDto(FleetModelEntry entry)
        {
            return new Fleet
            {
                No = (DefaultFleetNo)entry.FleetIdx,
                PosX = (int)entry.PosX,
                PosY = (int)entry.PosY,
                TargetPosX = (int)entry.TargetPosX,
                TargetPosY = (int)entry.TargetPosY,
                MoveStartUs = (I64Id)(entry.MoveStartUs.HasValue ? (long)entry.MoveStartUs.Value : 0L),
                EtaArrivalUs = (I64Id)0L,
                Speed = OceanConstants.OceanFleetSpeed,
                WaypointCount = 0,
            };
        }

        // Reconstructs the fleet's CURRENT interpolated world position from its model entry,
        // delegating to the SAME FleetMovementCalculator the client renders with. TargetAsync
        // uses this to root a new leg's start at where the fleet actually IS right now (the
        // offline analogue of go handleTarget's `ExpectedPosition(item, now, ...)`), so a
        // mid-flight retarget does not teleport the leg origin back to the prior leg's start.
        // `nowSec` is server-aligned Unix seconds; `tilemap` is the cleaned ocean tilemap.
        internal Vector2 CurrentInterpolatedPos(
            FleetModelEntry entry, WorldTilemapData tilemap, long nowSec)
        {
            Fleet dto = ToDto(entry);
            FleetMovementResult result = FleetMovementCalculator.Calculate(
                dto, OceanConstants.OceanFleetSpeed, tilemap, nowSec);
            return result.CurrentPos;
        }

        // Builds the PLAIN L2C FleetStatus fleet list from the model for publishing. The
        // casts are all SINGLE user-defined conversions:
        //   - No: FleetIdx (plain int) -> DefaultFleetNo wrapper, one cast.
        //   - PosX..TargetPosY: SecureInt -> plain int (the DTO fields are plain int), the
        //     single implicit deobfuscation hop, written explicit to match the wrapper-cast
        //     style of the other models.
        //   - MoveStartUs: null coalesces to 0L (offline fleets are at rest, so a NULL
        //     move-start emits 0), then one (I64Id) cast. SecureLong -> long is the
        //     deobfuscation hop, then long -> I64Id is the wrapper hop.
        //   - EtaArrivalUs = 0, WaypointCount = 0: offline fleets are stationary snapshots
        //     at load time; the client's FleetMovementCalculator recomputes ETA/path from
        //     pos/target/move_start, so emitting 0 here is correct (not "unknown").
        //   - Speed = OceanConstants.OceanFleetSpeed (float, implicitly widened to the DTO's
        //     double): the client fleet-speed constant, matching the server's
        //     genv.OceanFleetSpeed default.
        public List<Fleet> ToStatusDtos()
        {
            var fleets = new List<Fleet>(entries.Count);
            foreach (FleetModelEntry entry in entries)
            {
                fleets.Add(ToDto(entry));
            }
            return fleets;
        }

        // Records a new movement leg on the entry (the offline mirror of go handleTarget's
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
            entry.MoveStartUs = (SecureLong)moveStartSec;
        }

        // Records an arrival on the entry (the offline mirror of go handleArrive's in-memory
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
            entry.MoveStartUs = (SecureLong)nowSec;
        }
    }

    // One fleet in the authoritative model. Settable plain class (not a readonly record)
    // so FleetRowMapper.MapToModel can build it field-by-field, mirroring the FleetRow POCO
    // style. `internal` (not private) because FleetRowMapper lives in a sibling file and
    // constructs it; it is not part of the public model surface.
    //
    // The 4 positions are SecureInt-wrapped (the map coordinates a RAM scanner targets) and
    // MoveStartUs is a SecureLong? (the anti-cheat-relevant move-start timestamp; NULL = no
    // recorded move-start, i.e. an at-rest seeded fleet). FleetIdx is a plain int
    // (identity/index, not cheat-relevant).
    internal sealed class FleetModelEntry
    {
        public int FleetIdx { get; set; }

        public SecureInt PosX { get; set; }

        public SecureInt PosY { get; set; }

        public SecureInt TargetPosX { get; set; }

        public SecureInt TargetPosY { get; set; }

        public SecureLong? MoveStartUs { get; set; }
    }
}
#endif
