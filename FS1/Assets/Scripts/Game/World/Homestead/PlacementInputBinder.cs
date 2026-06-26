using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using FS1.Core.Toast;
using FS1.Models.Application;
using VContainer;

// ═══════════════════════════════════════════════════════════════════════════════
// PLACEMENT INPUT DESIGN NOTES
//
// [1] Mouse input is skipped when any touch is actively pressed.
//     InputSystem synthesizes mouse events from touch on mobile, which would
//     cause UpdateHover / TryConfirm to run twice for every touch event.
//
// [2] Touch: only the first actively-pressed touch is processed (break after first).
//     Multi-finger placement is not supported; additional fingers are ignored.
//
// [3] TryGetWorldPoint validates enter > 0f to guard against rays that are
//     parallel to or facing away from the ground plane (enter would be ≤ 0).
// ═══════════════════════════════════════════════════════════════════════════════

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Scene Binder that drives BuildPlacementService from mouse and touch input. Casts
    /// each frame's pointer position through the camera onto the iso XY plane
    /// (Plane normal = Vector3.forward), feeds the world point to UpdateHover,
    /// and confirms / cancels on tap / Esc.
    /// </summary>
    public sealed class PlacementInputBinder : MonoBehaviour
    {
        [SerializeField] private UnityEngine.Camera sceneCamera;

        private IBuildPlacementService placementService;
        private IReadOnlyBuildPlacementState placementState;
        private IReadOnlyGameplayInputBlockState inputBlock;
        private Plane groundPlane;

        [Inject]
        public void Construct(
            IBuildPlacementService placementService,
            IReadOnlyBuildPlacementState placementState,
            IReadOnlyGameplayInputBlockState inputBlock)
        {
            this.placementService = placementService;
            this.placementState = placementState;
            this.inputBlock = inputBlock;
        }

        private void Awake()
        {
            // The iso tilemap lies on the XY plane; rays from the camera travel along -Z,
            // so the ground plane normal is Vector3.forward (+Z).
            groundPlane = new Plane(Vector3.forward, Vector3.zero);
        }

        private void Update()
        {
            bool isPlacing = placementState != null && placementState.IsPlacing.Value;
            if (!isPlacing)
            {
                return;
            }

            // A placement cannot be confirmed while world interaction is blocked — closes the
            // pre-existing gap where placement ignored GameplayInputBlockState (e.g. the global
            // server-request input blocker, dialogue, or a tutorial raising the world key). Safe:
            // BuildPlacementService raises only SetMovementBlocker, never SetWorldInteractionBlocker,
            // so this early-return can never self-deadlock an in-progress placement.
            if (inputBlock != null && inputBlock.IsWorldInteractionBlocked.Value)
            {
                return;
            }

            UnityEngine.Camera cam = sceneCamera != null ? sceneCamera : UnityEngine.Camera.main;
            if (cam == null)
            {
                return;
            }

            // EventSystem.IsPointerOverGameObject uses UGUI hit-testing.
            // UI Toolkit is checked separately in UIToolkitHitTest.IsPointerOverUIToolkit,
            // but placement confirm only needs to block on UGUI elements (toolbar, etc.).
            bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

            HandleMousePlacement(cam, overUI);
            HandleTouchPlacement(cam, overUI);

            // Right-click and Escape always cancel, regardless of UI state.
            if (Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame)
            {
                placementService.Cancel();
            }

            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                placementService.Cancel();
            }
        }

        private void HandleMousePlacement(UnityEngine.Camera cam, bool overUI)
        {
            if (Mouse.current == null)
            {
                return;
            }

            // On touch devices, InputSystem synthesizes mouse events from touch input.
            // Skip the mouse path entirely when any touch is actively pressed to prevent
            // UpdateHover and TryConfirm from running twice on the same physical event.
            if (Touchscreen.current != null)
            {
                foreach (var t in Touchscreen.current.touches)
                {
                    if (t.press.isPressed)
                    {
                        return;
                    }
                }
            }

            Vector2 screenPos = Mouse.current.position.ReadValue();
            if (TryGetWorldPoint(cam, screenPos, out Vector3 worldPoint))
            {
                placementService.UpdateHover(worldPoint);
            }

            // Confirm on left-click, but only when the pointer is not over UGUI.
            if (!overUI && Mouse.current.leftButton.wasPressedThisFrame)
            {
                TryConfirm();
            }
        }

        private void HandleTouchPlacement(UnityEngine.Camera cam, bool overUI)
        {
            if (Touchscreen.current == null)
            {
                return;
            }

            foreach (var touch in Touchscreen.current.touches)
            {
                // Skip slots that are not currently pressed (may hold stale Ended entries).
                if (!touch.press.isPressed)
                {
                    continue;
                }

                var phase = touch.phase.ReadValue();

                // Update hover position for all in-progress touch phases so the ghost
                // preview follows the finger smoothly.
                if (phase == UnityEngine.InputSystem.TouchPhase.Began
                    || phase == UnityEngine.InputSystem.TouchPhase.Moved
                    || phase == UnityEngine.InputSystem.TouchPhase.Stationary)
                {
                    if (TryGetWorldPoint(cam, touch.position.ReadValue(), out Vector3 worldPoint))
                    {
                        placementService.UpdateHover(worldPoint);
                    }
                }

                // Confirm on the initial touch-down only (Began), not on Moved/Stationary.
                // This mirrors tap semantics: one confirm per press.
                if (phase == UnityEngine.InputSystem.TouchPhase.Began && !overUI)
                {
                    TryConfirm();
                }

                // Only process the first actively-pressed touch.
                // Multi-finger placement is not supported; ignore subsequent fingers.
                break;
            }
        }

        private bool TryGetWorldPoint(UnityEngine.Camera cam, Vector2 screenPos, out Vector3 worldPoint)
        {
            Ray ray = cam.ScreenPointToRay(screenPos);

            // enter > 0f: reject rays parallel to the plane (enter == 0) or facing away
            // (enter < 0, hit behind the camera). Both would produce invalid world positions.
            if (groundPlane.Raycast(ray, out float enter) && enter > 0f)
            {
                worldPoint = ray.GetPoint(enter);
                return true;
            }
            worldPoint = default;
            return false;
        }

        private void TryConfirm()
        {
            // Read validity before TryConfirm because the service may change state internally.
            bool isValid = placementState.IsPlacementValid.Value;
            bool placed = placementService.TryConfirm();
            if (!placed && !isValid)
            {
                ToastMsg.Show("Cannot place here");
            }
        }
    }
}
