using FS1.Core.Base;

namespace FS1.Models.Application
{
    public interface IReadOnlyGameplayInputBlockState
    {
        IReadOnlyReactiveProperty<bool> IsMovementBlocked { get; }
        IReadOnlyReactiveProperty<bool> IsCameraDragForced { get; }
        IReadOnlyReactiveProperty<bool> IsShortcutBlocked { get; }

        // World-tap (physics-raycast facility clicks) is consumed by FacilityClickHandler;
        // camera zoom (scroll / pinch) and camera pan (drag) by CameraFollow via
        // GameplayInputBinder. They are distinct aggregated bools (separate consumers,
        // independent keys) added for the cinematic "maximum input lock" — world tap, zoom,
        // and user drag-pan were NOT gated before (IsCameraDragForced only suppresses
        // auto-follow, it does NOT block the user grabbing and dragging the camera).
        IReadOnlyReactiveProperty<bool> IsWorldInteractionBlocked { get; }
        IReadOnlyReactiveProperty<bool> IsCameraZoomBlocked { get; }
        IReadOnlyReactiveProperty<bool> IsCameraPanBlocked { get; }
    }
}
