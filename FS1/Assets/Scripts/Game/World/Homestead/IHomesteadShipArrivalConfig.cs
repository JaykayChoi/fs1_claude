namespace FS1.Game.World.Homestead
{
    // Narrow read-only view of HomesteadConfig for the homestead ship-arrival animation.
    // Consumed only by HomesteadShipArrivalBinder. A separate interface (not folded
    // into IHomesteadMapConfig) because arrival timing is an unrelated concern from
    // map dimensions — see the "do not widen an existing interface" rule in GameConfig.cs.
    public interface IHomesteadShipArrivalConfig
    {
        // Duration (seconds) of the dock approach animation: the moving ship is shown
        // for this many seconds before the fleet's arrival time T, sliding from the
        // speed-derived lane start (ShipSpeed × (this − ShipDecelerationSeconds/2) cells
        // out) to the dock. Default 20s. Reused for the departure slide-out window (the
        // symmetric counterpart of the approach).
        float ShipArrivalSeconds { get; }

        // Duration (seconds) of the dock settle-hold applied SYMMETRICALLY to both
        // transitions: on arrival the moving ship is held at the dock for this long before
        // swapping to the static docked sprite; on departure the static dock is held for
        // this long before the ship slides out. Bridges the moving↔static sprite swap so it
        // is not an abrupt pop. Default 1s.
        float ShipDockHoldSeconds { get; }

        // Fixed cruise speed (cells/sec along the dock lane) of the homestead arrival ship —
        // independent of the OceanScene fleet's actual movement speed. The arrival animation is
        // cruise-then-decelerate: the ship holds this constant speed, then decelerates to a stop
        // over the last ShipDecelerationSeconds at the dock. The lane START distance is DERIVED
        // as ShipSpeed * (slideSeconds - ShipDecelerationSeconds/2). Both the real arrival
        // (slideSeconds = ShipArrivalSeconds) and the MQ1 tutorial (slideSeconds from
        // TutorialConfig) use this same speed + the same decel window, so the on-screen docking
        // is identical; only the cruise length differs. Default 3 reproduces the legacy real
        // arrival (60-cell lane / 20s).
        float ShipSpeed { get; }

        // Length (seconds) of the final deceleration phase: the ship eases from ShipSpeed to 0
        // (linear decel) over the last this-many seconds before the dock. The SAME absolute value
        // is used for the real arrival and the tutorial, so the decel zone (the only part on
        // camera) is pixel-identical between them. Clamped to the slide length internally.
        float ShipDecelerationSeconds { get; }
    }
}
