namespace FS1.Core.Config
{
    // Narrow runtime view of TutorialConfig (the ScriptableObject holding tutorial-presentation
    // tuning, grouped per main quest). Consumers inject this interface, never the concrete asset —
    // the same convention as GameConfig's narrow config interfaces (see GameConfig.cs header).
    public interface ITutorialConfig
    {
        // MQ1 (fleet-arrival) tutorial cinematic slide length (seconds): how long from the ship's
        // slide-in start until it docks. The ship moves at the fixed homestead cruise speed
        // (GameConfig.HomesteadShipSpeed) with the SAME deceleration zone as a real arrival, so
        // this value only changes the cruise length, never the on-screen speed. Default 3s.
        float MainQuest1ShipArrivalSeconds { get; }
    }
}
