namespace FS1.Core.Config
{
    // Narrow read-only view of GameConfig consumed by input/camera/player code.
    //
    // Exists so consumers (CameraFollow, PlayerController, GameplayInputBinder)
    // do not depend on the concrete GameConfig — they cannot accidentally read
    // unrelated fields (Homestead map dims, ping interval, pushd flags) and
    // tests can swap a fake without instantiating a full ScriptableObject.
    //
    // See GameConfig.cs for the global "no public fields" rule that motivates
    // this split.
    public interface IInputConfig
    {
        // Active control mode (Manual = keyboard/touch drives player,
        // Auto = AutoCharacterMover scripts the player). Drives both
        // PlayerController input branching and CameraFollow auto-follow.
        ControlMode ControlMode { get; }

        // Camera drag threshold in **squared pixels** (delta.sqrMagnitude).
        // Below this magnitude a pointer down→up sequence is treated as a tap,
        // not a camera drag. Default 9 ≈ 3px movement. Tune in the asset
        // Inspector — never hard-code per-call.
        float CameraDragThreshold { get; }
    }
}
