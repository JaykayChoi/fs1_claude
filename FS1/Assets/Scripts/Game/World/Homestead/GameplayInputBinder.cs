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
            input.IsCameraZoomBlocked.ValueChanged += OnZoomBlockedChanged;
            input.IsCameraPanBlocked.ValueChanged += OnPanBlockedChanged;
            OnMovementBlockedChanged(input.IsMovementBlocked.Value);
            OnCameraDragForcedChanged(input.IsCameraDragForced.Value);
            OnZoomBlockedChanged(input.IsCameraZoomBlocked.Value);
            OnPanBlockedChanged(input.IsCameraPanBlocked.Value);
        }

        private void OnDestroy()
        {
            if (input == null)
            {
                return;
            }
            input.IsMovementBlocked.ValueChanged -= OnMovementBlockedChanged;
            input.IsCameraDragForced.ValueChanged -= OnCameraDragForcedChanged;
            input.IsCameraZoomBlocked.ValueChanged -= OnZoomBlockedChanged;
            input.IsCameraPanBlocked.ValueChanged -= OnPanBlockedChanged;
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

        // Zoom block applies in ALL control modes (unlike movement/drag, which are gated on
        // Manual mode) — the cinematic must freeze zoom regardless of the active control scheme.
        private void OnZoomBlockedChanged(bool blocked)
        {
            if (cameraFollow == null)
            {
                return;
            }
            cameraFollow.IsZoomBlocked = blocked;
        }

        // Pan (user drag) block applies in ALL control modes, same as zoom. This is the gap
        // that left the camera draggable during the cinematic: OnCameraDragForcedChanged only
        // sets IsAutoFollowSuppressed (stops auto-follow), which never stopped user drag-pan.
        private void OnPanBlockedChanged(bool blocked)
        {
            if (cameraFollow == null)
            {
                return;
            }
            cameraFollow.IsPanBlocked = blocked;
        }
    }
}
