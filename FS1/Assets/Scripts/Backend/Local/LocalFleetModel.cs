#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Network;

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
    //   - MoveStartUs is PLAIN (and nullable): it is a microsecond timestamp, not a value
    //     a casual cheat targets, and NULL is meaningful (no recorded move-start).
    //
    // Offline fleets are STATIONARY at-rest snapshots — the Fleet movement mutations
    // (Target/Path/Arrive) are out of scope offline, and the client's
    // FleetMovementCalculator reconstructs any motion from pos/target/move_start. So
    // ToStatusDtos emits EtaArrivalUs = 0 and WaypointCount = 0 (the client recomputes
    // them), and Speed is the client fleet-speed constant (FleetStore.OceanFleetSpeedDefault),
    // the same default the client seeds before the first FleetStatus arrives.
    //
    // Fleet is LOAD-ONLY today (no IFleetBackend mutation goes through this model yet), but
    // it keeps the full triad + model for genv-parity and so a future fleet mutation drops
    // in identically.
    public sealed class LocalFleetModel
    {
        // The authoritative fleet entries. Mutated only through LoadFrom (full replace),
        // so callers never see a partially-rebuilt list.
        private readonly List<FleetModelEntry> entries = new List<FleetModelEntry>();

        // Replaces the model with the active save's rows — CLEAR-THEN-LOAD, never append,
        // so a reload (e.g. switching saves) cannot leave stale entries behind (full
        // replace is the only freshness guarantee). Each entry is built via
        // FleetRowMapper.MapToModel, which sets the 4 positions through a (SecureInt)-cast
        // from the plain row values — so no Secure* field is ever left `default`
        // (default(SecureInt) deobfuscates to a plaintext 0 a scanner could lock onto).
        public void LoadFrom(IEnumerable<FleetRow> rows)
        {
            entries.Clear();
            foreach (FleetRow row in rows)
            {
                entries.Add(FleetRowMapper.MapToModel(row));
            }
        }

        // Builds the PLAIN L2C FleetStatus fleet list from the model for publishing. The
        // casts are all SINGLE user-defined conversions (unlike LocalItemModel's amount,
        // which needs the double (I64Id)(long) hop because it is SecureLong feeding an
        // I64Id field — Fleet has no Secure*-to-wrapper hop):
        //   - No: FleetIdx (plain int) -> DefaultFleetNo wrapper, one cast.
        //   - PosX..TargetPosY: SecureInt -> plain int (the DTO fields are plain int), the
        //     single implicit deobfuscation hop, written explicit to match the wrapper-cast
        //     style of the other models.
        //   - MoveStartUs: null coalesces to 0L (offline fleets are at rest, so a NULL
        //     move-start emits 0), then one (I64Id) cast.
        //   - EtaArrivalUs = 0, WaypointCount = 0: offline fleets are stationary snapshots;
        //     the client's FleetMovementCalculator recomputes ETA/path from
        //     pos/target/move_start, so emitting 0 here is correct (not "unknown").
        //   - Speed = FleetStore.OceanFleetSpeedDefault (float, implicitly widened to the
        //     DTO's double): the client fleet-speed constant, matching the server's
        //     genv.OceanFleetSpeed default.
        public List<Fleet> ToStatusDtos()
        {
            var fleets = new List<Fleet>(entries.Count);
            foreach (FleetModelEntry entry in entries)
            {
                fleets.Add(new Fleet
                {
                    No = (DefaultFleetNo)entry.FleetIdx,
                    PosX = (int)entry.PosX,
                    PosY = (int)entry.PosY,
                    TargetPosX = (int)entry.TargetPosX,
                    TargetPosY = (int)entry.TargetPosY,
                    MoveStartUs = (I64Id)(entry.MoveStartUs ?? 0L),
                    EtaArrivalUs = (I64Id)0L,
                    Speed = FS1.Models.FleetStore.OceanFleetSpeedDefault,
                    WaypointCount = 0,
                });
            }
            return fleets;
        }
    }

    // One fleet in the authoritative model. Settable plain class (not a readonly record)
    // so FleetRowMapper.MapToModel can build it field-by-field, mirroring the FleetRow POCO
    // style. `internal` (not private) because FleetRowMapper lives in a sibling file and
    // constructs it; it is not part of the public model surface.
    //
    // Only the 4 positions are Secure*-wrapped — they are the map coordinates a RAM scanner
    // targets. FleetIdx is a plain int (identity/index, not cheat-relevant); MoveStartUs is
    // a plain nullable long (a timestamp, and NULL = no recorded move-start).
    internal sealed class FleetModelEntry
    {
        public int FleetIdx { get; set; }

        public SecureInt PosX { get; set; }

        public SecureInt PosY { get; set; }

        public SecureInt TargetPosX { get; set; }

        public SecureInt TargetPosY { get; set; }

        public long? MoveStartUs { get; set; }
    }
}
#endif
