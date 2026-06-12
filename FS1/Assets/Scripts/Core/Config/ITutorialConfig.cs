namespace FS1.Core.Config
{
    // Narrow runtime view of TutorialConfig (the ScriptableObject holding tutorial-presentation
    // tuning, grouped per main quest). Consumers inject this interface, never the concrete asset —
    // the same convention as GameConfig's narrow config interfaces (see GameConfig.cs header).
    public interface ITutorialConfig
    {
        // MQ1 (fleet-arrival) tutorial cinematic slide length (seconds): how long from the ship's
        // slide-in start until it docks. The ship moves at the fixed homestead cruise speed
        // (HomesteadConfig.ShipSpeed) with the SAME deceleration zone as a real arrival, so
        // this value only changes the cruise length, never the on-screen speed. Default 3s.
        float MainQuest1ShipArrivalSeconds { get; }

        // Whether the MQ1 fleet-arrival cinematic shows a skip button (top-right, identical look
        // to the prologue skip button). When true, the runner reveals the skip overlay for the
        // PlayAsync slide window and clicking it instantly docks the ship and completes the
        // cinematic via the SUCCESS path (start dialogue opens). Mirrors the prologue's own
        // IPrologueConfig.SkipButtonVisibility flag but kept on the cinematic's own config so the
        // homestead flow does not depend on the login-scoped prologue config. Default true.
        bool MainQuest1SkipButtonVisibility { get; }
    }
}
