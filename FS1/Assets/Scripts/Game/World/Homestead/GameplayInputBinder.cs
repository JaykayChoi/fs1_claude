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
    /// HomesteadScene adapter that bridges IGameplayInputBlockState to scene
    /// objects (PlayerController, CameraFollow). The state is owned by
    /// ProjectLifetimeScope; this Binder simply mirrors it onto scene objects.
    /// </summary>
    public sealed class GameplayInputBinder : MonoBehaviour
    {
        [SerializeField] private PlayerController playerController;
        [SerializeField] private CameraFollow cameraFollow;

        // ControlMode 만 본다 — IInputConfig 로 좁게 주입받는다 (GameConfig.cs 주석 규칙).
        private IInputConfig inputConfig;
        private IReadOnlyGameplayInputBlockState input;

        [Inject]
        public void Construct(IReadOnlyGameplayInputBlockState input, IInputConfig inputConfig)
        {
            this.input = input;
            this.inputConfig = inputConfig;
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
            return inputConfig != null && inputConfig.ControlMode == ControlMode.Manual;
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
