#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Network;

namespace FS1.Backend.Local
{
    // The Shipyard domain's in-memory authoritative model — the localbackend mirror of the go
    // server's genv.FShipyard (LOCALBACKEND.md §3/§4). ONE shipyard per user (unlike the fleet
    // model's list), so this holds a single set of Secure*-wrapped fields rather than a list of
    // entries. It HOLDS the cheat-relevant numerics obfuscated and EMITS the PLAIN co.Shipyard
    // DTO that rides FleetStatus (published by LocalFleetBackend — the SOLE publisher, since the
    // go wire carries shipyard only inside FFleetStatus.Shipyard, never as its own status event).
    //
    // What is wrapped and why (STEAM_BUILD_MODE.md Layer 2 — all cheat-relevant):
    //   - Level / Exp: the shipyard's progression curve. A RAM editor bumping either would let a
    //     player build higher-tier ships (ShipyardLevelLimit gate) for free — so both are SecureInt.
    //   - BuildingShipNo: the in-progress build slot (0 = idle). Editing it to 0 would let a
    //     second build start while one is in progress (bypass the ShipyardBusy gate), or forge a
    //     build that was never paid for — SecureInt.
    //   - BuildingStartUnixSec: the build-start timestamp (unix SECONDS verbatim, never *1e6). The
    //     getShip too-early gate is `now - start >= ShipbuildingTimeSec`, so pushing start far into
    //     the past would force an instant free ship — SecureLong.
    // None is ever left `default` (default(SecureInt) deobfuscates to a plaintext 0 a scanner could
    // lock onto): LoadFrom re-wraps every field, defaulting a rowless user to {level 1, exp 0,
    // building 0, start 0} (the go LoadShipyard sql.ErrNoRows → NewShipyard() mirror).
    public sealed class LocalShipyardModel
    {
        // The single authoritative shipyard fields. Mutated only through LoadFrom (full replace)
        // and the ApplyBuildShip/ApplyGetShip mutators (mutate-after-commit), so callers never see
        // partially-rebuilt state.
        public SecureInt Level { get; private set; }

        public SecureInt Exp { get; private set; }

        public SecureInt BuildingShipNo { get; private set; }

        public SecureLong BuildingStartUnixSec { get; private set; }

        // The save id this model was last loaded for — the localbackend freshness stamp
        // (LOCALBACKEND.md G1). The buildShip/getShip mutations reject InvalidState when it is
        // null (never loaded) or != backend.ActiveSaveId (a singleton model left over from a
        // different save). Mirrors LocalFleetModel.LoadedForSaveId.
        public SaveId? LoadedForSaveId { get; private set; }

        // Replaces the model with the active save's shipyard row — CLEAR-THEN-LOAD (a rowless
        // user defaults to {1,0,0,0}, mirroring the go LoadShipyard NewShipyard() default), and
        // stamps the loaded save id for the mutation freshness guard. Every field is re-wrapped
        // through (SecureInt)/(SecureLong) so no Secure* field is ever left `default`. The shipyard
        // is one row per user, so at most one row is present; extra rows (impossible under the PK)
        // would be ignored — the first wins.
        public void LoadFrom(IEnumerable<ShipyardRow> rows, SaveId? loadedForSaveId)
        {
            ShipyardRow row = null;
            if (rows != null)
            {
                foreach (ShipyardRow r in rows)
                {
                    row = r;
                    break;
                }
            }

            if (row != null)
            {
                Level = (SecureInt)row.Level;
                Exp = (SecureInt)row.Exp;
                BuildingShipNo = (SecureInt)row.BuildingShipNo;
                BuildingStartUnixSec = (SecureLong)row.BuildingStartUnixSec;
            }
            else
            {
                // Rowless user = the default shipyard (go NewShipyard(): level 1, everything else 0).
                Level = (SecureInt)1;
                Exp = (SecureInt)0;
                BuildingShipNo = (SecureInt)0;
                BuildingStartUnixSec = (SecureLong)0L;
            }

            LoadedForSaveId = loadedForSaveId;
        }

        // Builds the PLAIN co.Shipyard DTO from the Secure* model — the single Secure*->plain
        // unwrap, consumed by LocalFleetBackend when it composes FleetStatus.Shipyard and by the
        // buildShip/getShip mutation replies.
        //
        // F4 (idle wire parity, mirror of go ToProtoShipyard): building_start_unix_sec is emitted
        // as 0 whenever BuildingShipNo == 0 — NEVER a stored timestamp. building_ship_no == 0 is
        // the single idle truth on BOTH runtimes; getShip leaves the stored start at its prior
        // value (harmless under this gate), so reading the raw start while idle would leak a
        // non-zero value the go server never emits. Only when a build is in progress does the real
        // start go on the wire.
        public Shipyard ToWireDto()
        {
            int buildingShipNo = (int)BuildingShipNo;
            long start = buildingShipNo == 0 ? 0L : (long)BuildingStartUnixSec;
            return new Shipyard
            {
                Level = (int)Level,
                Exp = (int)Exp,
                BuildingShipNo = (ShipNo)buildingShipNo,
                BuildingStartUnixSec = (I64Id)start,
            };
        }

        // True when a build is in progress (BuildingShipNo != 0). The buildShip busy-gate reads
        // this (deobfuscation runs on plaintext a scanner cannot locate).
        public bool IsBuilding()
        {
            return (int)BuildingShipNo != 0;
        }

        // Records the START of a build on the model (the post-commit half of buildShip —
        // mutate-after-commit, so model == DB). Re-wraps every field so no Secure* field is left
        // default. `startSec` is unix SECONDS.
        public void ApplyBuildShip(int shipNo, long startSec)
        {
            BuildingShipNo = (SecureInt)shipNo;
            BuildingStartUnixSec = (SecureLong)startSec;
        }

        // Records a COLLECTED build on the model (the post-commit half of getShip): clears the
        // build slot and advances the exp/level curve. `newExp` is the post-grant cumulative exp;
        // `newLevel` is CmsEx.ShipyardLevelFromExp(newExp) the caller already computed.
        // Mutate-after-commit; every field re-wrapped so none is left default. BuildingStartUnixSec
        // is intentionally left at its prior value — the idle wire value gates on BuildingShipNo ==
        // 0 (F4), so a stale start is never observable, and the next buildShip overwrites it.
        public void ApplyGetShip(int newExp, int newLevel)
        {
            BuildingShipNo = (SecureInt)0;
            Exp = (SecureInt)newExp;
            Level = (SecureInt)newLevel;
        }
    }
}
#endif
