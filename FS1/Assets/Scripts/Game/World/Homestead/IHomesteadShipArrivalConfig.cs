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
        // speed over the fixed +StartCellOffsetX-tile approach.
        float ShipArrivalSeconds { get; }
    }
}
