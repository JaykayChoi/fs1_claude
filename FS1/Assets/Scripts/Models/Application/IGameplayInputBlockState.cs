namespace FS1.Models.Application
{
    public interface IGameplayInputBlockState : IReadOnlyGameplayInputBlockState
    {
        void SetMovementBlocker(string key, bool blocked);
        void SetCameraDragForce(string key, bool forced);
        void SetShortcutBlocker(string key, bool blocked);
        void SetWorldInteractionBlocker(string key, bool blocked);
        void SetCameraZoomBlocker(string key, bool blocked);
        void SetCameraPanBlocker(string key, bool blocked);
    }
}
