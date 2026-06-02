namespace FS1.Game.World.Homestead
{
    // Narrow read-only view of GameConfig for the homestead ship-arrival animation.
    // Consumed only by HomesteadShipArrivalBinder. A separate interface (not folded
    // into IHomesteadMapConfig) because arrival timing is an unrelated concern from
    // map dimensions — see the "do not widen an existing interface" rule in GameConfig.cs.
    public interface IHomesteadShipArrivalConfig
    {
        // Duration (seconds) of the dock approach animation: the moving ship is shown
        // for this many seconds before the fleet's arrival time T, sliding from the
        // off-screen start cell to the dock. Default 20s matches the shipani-20 test
        // speed over the fixed +StartCellOffsetX-tile approach. Reused for the departure
        // slide-out window (it is the symmetric counterpart of the approach).
        float ShipArrivalSeconds { get; }

        // Duration (seconds) of the dock settle-hold applied SYMMETRICALLY to both
        // transitions: on arrival the moving ship is held at the dock for this long before
        // swapping to the static docked sprite; on departure the static dock is held for
        // this long before the ship slides out. Bridges the moving↔static sprite swap so it
        // is not an abrupt pop. Default 1s.
        float ShipDockHoldSeconds { get; }
    }
}
