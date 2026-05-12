using UnityEngine;
using FS1.Core.Config;
using FS1.Game.Camera;
using FS1.Game.Player;
using FS1.Models.Application;
using VContainer;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// IslandScene-only adapter that bridges IGameplayInputBlockState to scene
    /// objects (PlayerController, CameraFollow). The state is owned by
    /// ProjectLifetimeScope; this Binder simply mirrors it onto scene objects.
    /// </summary>
    public sealed class GameplayInputBinder : MonoBehaviour
    {
        [SerializeField] private GameConfig gameConfig;
        [SerializeField] private PlayerController playerController;
        [SerializeField] private CameraFollow cameraFollow;

        private IReadOnlyGameplayInputBlockState input;

        [Inject]
        public void Construct(IReadOnlyGameplayInputBlockState input)
        {
            this.input = input;
        }

        private void Start()
        {
            if (input == null)
            {
                return;
            }
            input.IsMovementBlocked.ValueChanged += OnMovementBlockedChanged;
            input.IsCameraDragForced.ValueChanged += OnCameraDragForcedChanged;
            OnMovementBlockedChanged(input.IsMovementBlocked.Value);
            OnCameraDragForcedChanged(input.IsCameraDragForced.Value);
        }

        private void OnDestroy()
        {
            if (input == null)
            {
                return;
            }
            input.IsMovementBlocked.ValueChanged -= OnMovementBlockedChanged;
            input.IsCameraDragForced.ValueChanged -= OnCameraDragForcedChanged;
        }

        private bool IsManualMode()
        {
            return gameConfig != null && gameConfig.controlMode == ControlMode.Manual;
        }

        private void OnMovementBlockedChanged(bool blocked)
        {
            if (!IsManualMode() || playerController == null)
            {
                return;
            }
            playerController.IsMovementBlocked = blocked;
        }

        private void OnCameraDragForcedChanged(bool forced)
        {
            if (!IsManualMode() || cameraFollow == null)
            {
                return;
            }
            cameraFollow.IsAutoFollowSuppressed = forced;
        }
    }
}
