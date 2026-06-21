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

        // Snap-to-navigable search radii (tiles). When a coordinate lands on a
        // non-navigable (land) tile, the snap searches this many tiles outward for the
        // nearest navigable ocean tile. Mirrored on the server
        // (go/lobbyd/genv/ocean_pathfinder.go).

        // Standard radius for goal / endpoint snapping during normal pathfinding
        // (OceanPathfinder.FindPath / TrySnapToNavigable default + routine pre-snaps). One
        // value suffices for every port now that OceanReachability collapses the world into
        // a single navigable component.
        public const int NavigableTileSnapToOceanSearchRadius = 20;

        // Wider radius used only when the normal snap fails and a fleet's position must be
        // recovered (the arrive self-repair path) — a known-bad pocket needs a larger
        // escape budget.
        public const int NavigableTileSnapSearchRadiusForRepair = 50;

        // Port dock-tile resolution search window (tiles). A DIFFERENT concept from the
        // navigable-snap radii above: this is the half-extent of the box scanned AROUND a
        // port to pick the sea tile the fleet is sent to (nearest-to-port, fleet-side
        // tie-break; see PortDockTileResolver). A 31x31 window (radius 15) is ample for
        // every current port — one IsLand check per candidate, invisible at click cadence.
        public const int PortDockTileSearchRadius = 15;
    }
}
