namespace FS1.Core.Ocean
{
    /// <summary>
    /// Shared ocean gameplay constants. Canonical home for values the Core and
    /// Backend layers need without depending on FS1.Game.Ocean scene types.
    ///
    /// OceanFleetSpeed matches the server's genv.OceanFleetSpeed (= 1.0). The
    /// client seeds ShipController with this value before the first FleetStatus
    /// arrives so the first frame of movement uses the same speed the server will
    /// assert in its response. FleetStore.OceanFleetSpeedDefault re-exports this
    /// constant for source-compatibility with existing call sites.
    ///
    /// MUST stay in sync with go/lobbyd/genv/fleet.go OceanFleetSpeed and the
    /// RunFleetStoreTests guard — a client/server drift makes fleet positions and
    /// ETAs disagree (the OceanSceneManager divergence fallback then fires).
    /// </summary>
    public static class OceanConstants
    {
        public const float OceanFleetSpeed = 1f;
    }
}
