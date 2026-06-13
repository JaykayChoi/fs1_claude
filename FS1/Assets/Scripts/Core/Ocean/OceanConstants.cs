namespace FS1.Core.Ocean
{
    /// <summary>
    /// Shared ocean gameplay constants. Canonical home for values the Core and
    /// Backend layers need without depending on FS1.Game.Ocean scene types.
    ///
    /// OceanFleetSpeed MUST equal the server's genv.OceanFleetSpeed. The client
    /// seeds ShipController with this value before the first FleetStatus arrives so
    /// the first frame of movement uses the same speed the server will assert in its
    /// response. FleetStore.OceanFleetSpeedDefault re-exports this constant.
    ///
    /// This value is mirrored in THREE places (this client const,
    /// go/lobbyd/genv/fleet.go, and the RunFleetStoreTests guard); a client/server
    /// drift makes fleet positions and ETAs disagree (the OceanSceneManager
    /// divergence fallback then fires). Change all three at once with
    /// `tools/set_ocean_fleet_speed.py &lt;value&gt;`.
    /// </summary>
    public static class OceanConstants
    {
        public const float OceanFleetSpeed = 1f;

        /// <summary>
        /// Port number of the homestead (정착지) — the settlement port the first fleet
        /// departs from and returns to. Previously duplicated as a private const in
        /// HomesteadShipArrivalBinder and OceanRedDotTracker; promoted here so non-scene
        /// callers (e.g. the storage popup deciding whether to show the ship hold) share
        /// one source of truth.
        /// </summary>
        public const int HomesteadPortNo = 1;

        /// <summary>
        /// Squared tile radius around the homestead port within which the first fleet is
        /// considered "docked at home" (4-tile radius, squared). A fleet whose squared
        /// distance to the homestead port is &lt;= this is at the settlement.
        /// </summary>
        public const int HomeRadiusSqTiles = 16;
    }
}
