using System.Collections.Generic;
using FS1.Core.Base;

namespace FS1.Models.Application
{
    /// <summary>
    /// Multi-key blocker set. Any source (UI, cutscene, tutorial) can hold a
    /// blocker; the aggregated bool flips false only when no key remains.
    /// </summary>
    public sealed class GameplayInputBlockState : IGameplayInputBlockState
    {
        private readonly HashSet<string> movementBlockers = new();
        private readonly HashSet<string> cameraDragForcers = new();
        private readonly HashSet<string> shortcutBlockers = new();
        private readonly HashSet<string> worldInteractionBlockers = new();
        private readonly HashSet<string> cameraZoomBlockers = new();
        private readonly HashSet<string> cameraPanBlockers = new();

        private readonly ReactiveProperty<bool> isMovementBlocked = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<bool> isCameraDragForced = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<bool> isShortcutBlocked = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<bool> isWorldInteractionBlocked = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<bool> isCameraZoomBlocked = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<bool> isCameraPanBlocked = new ReactiveProperty<bool>(false);

        public IReadOnlyReactiveProperty<bool> IsMovementBlocked => isMovementBlocked;
        public IReadOnlyReactiveProperty<bool> IsCameraDragForced => isCameraDragForced;
        public IReadOnlyReactiveProperty<bool> IsShortcutBlocked => isShortcutBlocked;
        public IReadOnlyReactiveProperty<bool> IsWorldInteractionBlocked => isWorldInteractionBlocked;
        public IReadOnlyReactiveProperty<bool> IsCameraZoomBlocked => isCameraZoomBlocked;
        public IReadOnlyReactiveProperty<bool> IsCameraPanBlocked => isCameraPanBlocked;

        public void SetMovementBlocker(string key, bool blocked)
        {
            ApplyBlocker(movementBlockers, key, blocked);
            isMovementBlocked.Value = movementBlockers.Count > 0;
        }

        public void SetCameraDragForce(string key, bool forced)
        {
            ApplyBlocker(cameraDragForcers, key, forced);
            isCameraDragForced.Value = cameraDragForcers.Count > 0;
        }

        public void SetShortcutBlocker(string key, bool blocked)
        {
            ApplyBlocker(shortcutBlockers, key, blocked);
            isShortcutBlocked.Value = shortcutBlockers.Count > 0;
        }

        public void SetWorldInteractionBlocker(string key, bool blocked)
        {
            ApplyBlocker(worldInteractionBlockers, key, blocked);
            isWorldInteractionBlocked.Value = worldInteractionBlockers.Count > 0;
        }

        public void SetCameraZoomBlocker(string key, bool blocked)
        {
            ApplyBlocker(cameraZoomBlockers, key, blocked);
            isCameraZoomBlocked.Value = cameraZoomBlockers.Count > 0;
        }

        public void SetCameraPanBlocker(string key, bool blocked)
        {
            ApplyBlocker(cameraPanBlockers, key, blocked);
            isCameraPanBlocked.Value = cameraPanBlockers.Count > 0;
        }

        private static void ApplyBlocker(HashSet<string> set, string key, bool enabled)
        {
            if (enabled)
            {
                set.Add(key);
            }
            else
            {
                set.Remove(key);
            }
        }
    }
}
