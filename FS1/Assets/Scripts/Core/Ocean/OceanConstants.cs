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
        // TODO: 함대 속도 구현 후 삭제
        public const float OceanFleetSpeed = 1f;
    }
}
