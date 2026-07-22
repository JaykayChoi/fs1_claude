using FS1.Core.Config;
using FS1.Core.UI;
using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Game.World.Coords;
using FS1.Models.Application;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using VContainer;

// ═══════════════════════════════════════════════════════════════════════════════
// INPUT SYSTEM PITFALLS — read before touching this file
//
// [1] Touchscreen.current != null does NOT mean the device is a phone.
//     On PC, Unity Input System registers a Touchscreen device (for simulated
//     touch from mouse). Always combine with a press.isPressed count check.
//
// [2] Touch takes priority: the mouse drag branch is gated on activeTouchCount == 0, so a
//     finger is driven only by the touch branch and the mouse path never competes with it
//     mid-gesture (mirrors OceanCamera's unified pointer — touch first, mouse only when no
//     finger is down). Safe on desktop: with no pointer→touch simulation a mouse press creates
//     no pressed touch (verified), so activeTouchCount stays 0 there and mouse drag runs.
//
// [3] Use press.isPressed to count active touches, NOT slot indices.
//     touches[0] / touches[1] can hold stale Ended-phase entries for one frame
//     after a finger lifts. Iterating by press.isPressed skips those.
//
// [4] Drag-pan release is detected by pointer STATE, not the touch Ended phase. A single-finger
//     lift makes activeTouchCount 0 on the release frame, which SKIPS the touch branch (gated
//     activeTouchCount == 1), so a phase-based reset inside it never runs and isDragPanning would
//     stick true — panning the world on every later touch, including over UI. The reset at the
//     end of HandleDragPan clears it whenever no finger is down AND the mouse button is not held;
//     the mouse-held exclusion is what keeps it from cancelling a desktop mouse drag (where
//     activeTouchCount is always 0).
//
// [5] IsCameraMovedSincePress is shared with FacilityClickHandler (N instances).
//     Only the camera sets it to true. FacilityClickHandler resets it to false
//     ONLY at press start — never at release — to avoid a multi-instance race.
// ═══════════════════════════════════════════════════════════════════════════════

namespace FS1.Game.Camera
{
    public sealed class CameraFollow : MonoBehaviour
    {
        [SerializeField]
        private Transform target;

        [SerializeField]
        private float smoothSpeed = 5f;

        [SerializeField]
        private Vector3 offset = new Vector3(0f, 0f, -10f);

        [SerializeField]
        private float minZoom = 3f;

        [SerializeField]
        private float maxZoom = 20f;

        [SerializeField]
        private float zoomSpeed = 64f;

        [SerializeField]
        private float zoomSmoothSpeed = 8f;

        // GameConfig 의 ControlMode / CameraDragThreshold 만 필요 — IInputConfig 로 좁게
        // [Inject] 받는다. concrete GameConfig 의존 금지 (GameConfig.cs 상단 주석 규칙).
        private IInputConfig inputConfig;

        [SerializeField]
        private float dragPanSpeed = 0.01f;

        [SerializeField]
        private float defaultZoom = 6f;

        private UnityEngine.Camera cam;
        private float targetZoom;
        private Vector2 dragPanOrigin;
        private bool isDragPanning;
        private bool userHasPanned;

        // Pinch carry-over (baseline latch + previous distance), now owned by the shared
        // CameraZoomInput helper so OceanCamera and CameraFollow share one pinch implementation.
        private CameraZoomInput.PinchState pinchState;

        // Tracks whether the PREVIOUS frame had 2+ active touches.
        // Used to detect the pinch→single-finger transition: when wasMultiTouch is true
        // but isMultiTouch is now false, we reset isDragPanning so dragPanOrigin is
        // re-captured from the current finger position — otherwise the camera jumps
        // from the old origin to wherever the remaining finger is.
        private bool wasMultiTouch;

        // Pan clamp bounds in world space — the owned-area bounding box already expanded by
        // the overscroll margin, pushed by CameraZoomBoundsBinder.SetPanBounds whenever the
        // owned area changes. The clamp (ClampToPanBounds) is zoom-AWARE: it insets these by
        // the current half-viewport, so the pannable range grows as you zoom in and shrinks as
        // you zoom out. CameraFollow is the single owner of the camera transform — the binder
        // no longer writes the transform itself, which avoids two LateUpdate writers fighting.
        private bool hasPanBounds;
        private float panMinX;
        private float panMaxX;
        private float panMinY;
        private float panMaxY;

        // Renamed from ForceDragPan: this flag suppresses auto-follow (camera tracking the
        // player target). It does NOT actively force drag panning. Set by GameplayInputBinder
        // when the bottom tray is open so the camera stays where the user placed it.
        public bool IsAutoFollowSuppressed { get; set; }

        // Binder-pushed bool (same precedent as IsAutoFollowSuppressed): when true, scroll-wheel
        // and pinch zoom are inert. Wired from IReadOnlyGameplayInputBlockState.IsCameraZoomBlocked
        // via GameplayInputBinder for the cinematic "maximum input lock". Zoom is gated separately
        // from camera drag because SetCameraDragForce only suppresses auto-follow, not zoom.
        public bool IsZoomBlocked { get; set; }

        // Binder-pushed bool: when true, ALL user camera drag-pan (mouse drag + single-finger
        // touch drag) is inert. Wired from IReadOnlyGameplayInputBlockState.IsCameraPanBlocked
        // via GameplayInputBinder for the cinematic "maximum input lock".
        // CRITICAL: this is distinct from IsAutoFollowSuppressed. IsAutoFollowSuppressed only
        // stops the camera from tracking the player target; it does NOT stop the user from
        // grabbing and dragging the camera. During the MQ1 arrival cinematic the camera is
        // hard-pinned on the dock, so user drag must be fully blocked here.
        public bool IsPanBlocked { get; set; }

#if UNITY_EDITOR
        // Passive diagnostic (editor-only, never alters behavior): frames HandleDragPan was
        // short-circuited by IsPanBlocked. Read by play-mode MQ1 diagnostics to confirm the
        // drag block engaged during the cinematic.
        public static int PanBlockedFrameCount;
#endif

        private IInteractionState interaction;

        [Inject]
        public void Construct(IInteractionState interaction, IInputConfig inputConfig)
        {
            this.interaction = interaction;
            this.inputConfig = inputConfig;
        }

        private void Awake()
        {
            cam = GetComponent<UnityEngine.Camera>();
            targetZoom = defaultZoom;
            cam.orthographicSize = defaultZoom;
            // Y-sort handled via manual sortingOrder on each sprite.
        }

        private void LateUpdate()
        {
            HandleDragPan();

            if (!isDragPanning && !userHasPanned && target != null)
            {
                bool autoFollow = inputConfig == null
                    || inputConfig.ControlMode == ControlMode.Manual;
                if (autoFollow && !IsAutoFollowSuppressed)
                {
                    var desiredPosition = target.position + offset;
                    var smoothed = Vector3.Lerp(
                        transform.position, desiredPosition, smoothSpeed * Time.deltaTime);
                    smoothed = SnapToPixelGrid(smoothed);
                    transform.position = smoothed;
                }
            }

            HandleMouseZoom();
            HandlePinchZoom();

            cam.orthographicSize = Mathf.Lerp(
                cam.orthographicSize, targetZoom, zoomSmoothSpeed * Time.deltaTime);

            // Must run LAST — after the drag write AND after the zoom lerp — so the clamp is
            // evaluated against the CURRENT (this-frame) orthographic size. This is what makes
            // the pan limit depend on the live zoom and makes zoom-out recenter smoothly.
            ClampToPanBounds();
        }

        public void SnapTo(Vector3 worldPos)
        {
            transform.position = new Vector3(worldPos.x, worldPos.y, transform.position.z);
            userHasPanned = true;
        }

        // Friend-homestead visit (친구 마을 방문): the own PlayerController is disabled while visiting,
        // so there is no follow target. Point the free camera at a neutral homestead anchor (the
        // caller passes the friend's owned-area centre) and stop auto-follow, while leaving the user's
        // pan/zoom fully working — the visit is view-only. Clearing `target` (belt-and-suspenders with
        // userHasPanned) makes the LateUpdate auto-follow branch inert regardless of the pan flag.
        // READ-ONLY INVARIANT: this touches only the camera transform; it writes no player/account/
        // scene state, so it cannot mutate the visited player's data.
        public void SetVisitorNeutralAnchor(Vector3 worldPos)
        {
            target = null;
            userHasPanned = true;
            transform.position = new Vector3(worldPos.x, worldPos.y, transform.position.z);
        }

        // Called by CameraZoomBoundsBinder whenever the owned area changes. The bounds are the
        // owned-area world bounding box ALREADY expanded by the overscroll margin. The zoom-aware
        // inset by the current half-viewport happens in ClampToPanBounds, not here.
        public void SetPanBounds(float minX, float maxX, float minY, float maxY)
        {
            panMinX = minX;
            panMaxX = maxX;
            panMinY = minY;
            panMaxY = maxY;
            hasPanBounds = true;
        }

        private void ClampToPanBounds()
        {
            if (!hasPanBounds || cam == null)
            {
                return;
            }

            // Half-viewport in world units at the CURRENT (per-frame, smoothed) zoom.
            // Because orthographicSize is lerped toward targetZoom each frame, evaluating the
            // clamp against it makes the allowed center-region grow/shrink gradually with the
            // zoom animation — so zooming out eases the camera center inward instead of snapping.
            float halfH = cam.orthographicSize;
            float halfW = cam.orthographicSize * cam.aspect;

            // Keep the viewport inside the bounds: the center may range over
            // [min + halfViewport, max - halfViewport]. When the viewport is larger than the
            // bounds on an axis (zoomed far enough out), the range inverts → lock to the bounds
            // center on that axis. The crossover is continuous: the range collapses exactly to the
            // center at the inversion point, so there is no visible jump between pan and lock.
            float xLo = panMinX + halfW;
            float xHi = panMaxX - halfW;
            float yLo = panMinY + halfH;
            float yHi = panMaxY - halfH;

            Vector3 p = transform.position;
            p.x = xLo <= xHi ? Mathf.Clamp(p.x, xLo, xHi) : (panMinX + panMaxX) * 0.5f;
            p.y = yLo <= yHi ? Mathf.Clamp(p.y, yLo, yHi) : (panMinY + panMaxY) * 0.5f;
            transform.position = p;
        }

        private void HandleMouseZoom()
        {
            if (IsZoomBlocked)
            {
                return;
            }

            if (Mouse.current == null)
            {
                return;
            }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // The console captures keyboard/scroll input while open; release
            // builds compile the whole console subsystem out, so this guard
            // must vanish with it.
            if (FS1.Game.DebugTools.ConsoleCommand.IsOpen)
            {
                return;
            }
#endif

            // Read the wheel first (a pure, side-effect-free read) and bail when there is no
            // scroll — this skips the UIToolkitHitTest below on every no-input frame. The hit-test
            // is the client's one systemic per-frame allocation source (see UIToolkitHitTest);
            // running it every frame regardless of wheel input was pure waste.
            float scroll = CameraZoomInput.ReadWheel();
            if (Mathf.Abs(scroll) <= 0.01f)
            {
                return;
            }

            // There IS scroll: suppress the zoom when the pointer is over a UI Toolkit panel so a
            // wheel over an open popup / HUD never zooms the world behind it.
            if (UIToolkitHitTest.IsPointerOverUIToolkit(Mouse.current.position.ReadValue()))
            {
                return;
            }

            targetZoom -= scroll * zoomSpeed * 0.01f;
            targetZoom = Mathf.Clamp(targetZoom, minZoom, maxZoom);
        }

        private void HandlePinchZoom()
        {
            if (IsZoomBlocked)
            {
                return;
            }

            // Guard above runs first; the shared helper reads the two-finger gesture and the
            // baseline-latch (returns 0 on the baseline frame / when fewer than two fingers).
            // The additive orthographic-size mapping + clamp stay here, unchanged.
            float delta = CameraZoomInput.ReadPinchDelta(ref pinchState);
            if (delta != 0f)
            {
                targetZoom -= delta * zoomSpeed * 0.01f;
                targetZoom = Mathf.Clamp(targetZoom, minZoom, maxZoom);
            }
        }

        private Vector3 SnapToPixelGrid(Vector3 position)
        {
            float unitsPerPixel = 2f * cam.orthographicSize / cam.pixelHeight;
            position.x = Mathf.Round(position.x / unitsPerPixel) * unitsPerPixel;
            position.y = Mathf.Round(position.y / unitsPerPixel) * unitsPerPixel;
            return position;
        }

        private void HandleDragPan()
        {
            // Cinematic / full-lock guard: when the camera is hard-pinned (MQ1 arrival
            // cinematic), all user drag-pan is inert. Reset isDragPanning so a drag in
            // progress when the block engages does not resume — and so the block lifting
            // mid-press cannot apply a stale, huge delta from the original press origin.
            if (IsPanBlocked)
            {
                isDragPanning = false;
#if UNITY_EDITOR
                // Passive seam: counts frames the pan guard was active. Non-zero during a
                // play-mode MQ1 run proves the drag block actually engaged (not set-but-ignored).
                PanBlockedFrameCount++;
#endif
                return;
            }

            if (interaction != null && interaction.IsDraggingFacility.Value)
            {
                isDragPanning = false;
                return;
            }

            // Count actively-pressed touches once here; used by both the pinch-transition
            // detection and the single-finger drag branch below.
            // IMPORTANT: count by press.isPressed, not by Touchscreen.current.touches.Count.
            // The Count includes all touch slots, many of which hold stale Ended-phase entries.
            int activeTouchCount = 0;
            if (Touchscreen.current != null)
            {
                foreach (var t in Touchscreen.current.touches)
                {
                    if (t.press.isPressed)
                    {
                        activeTouchCount++;
                    }
                }
            }

            bool isMultiTouch = activeTouchCount >= 2;

            // Pinch→single-finger transition guard:
            // When two fingers were down last frame and now only one remains, the surviving
            // finger's position is likely far from the old dragPanOrigin. Without this reset,
            // the delta would be huge and the camera would jump.
            // Fix: reset isDragPanning so the Began phase re-captures dragPanOrigin from
            // the surviving finger's current position on the next frame.
            if (wasMultiTouch && !isMultiTouch)
            {
                isDragPanning = false;
            }
            wasMultiTouch = isMultiTouch;

            float dragThreshold = inputConfig != null ? inputConfig.CameraDragThreshold : 9f;

            // ── Mouse drag pan ───────────────────────────────────────────────────────────
            // Gated on activeTouchCount == 0 so a real finger is NEVER also processed as a
            // mouse drag (touch priority — see pitfall [2]). On desktop a mouse press creates
            // no pressed touch, so this stays 0 and mouse drag works normally.
            if (Mouse.current != null && activeTouchCount == 0)
            {
                Vector2 mousePos = Mouse.current.position.ReadValue();
                if (Mouse.current.leftButton.wasPressedThisFrame
                    && !(interaction != null && interaction.IsPointerDownOnBottomTray.Value)
                    && !UIToolkitHitTest.IsPointerOverUIToolkit(mousePos))
                {
                    dragPanOrigin = mousePos;
                    isDragPanning = true;
                }

                if (isDragPanning && Mouse.current.leftButton.isPressed)
                {
                    Vector2 current = Mouse.current.position.ReadValue();
                    Vector2 delta = current - dragPanOrigin;

                    // dragThreshold is sqrMagnitude (pixels²), not pixel distance.
                    // Default 9 ≈ 3 px movement. Tune via IInputConfig.CameraDragThreshold
                    // (backed by GameConfig.asset cameraDragThreshold field).
                    if (delta.sqrMagnitude > dragThreshold)
                    {
                        transform.position -= (Vector3)(delta * dragPanSpeed);
                        dragPanOrigin = current;
                        userHasPanned = true;

                        // Signal that the camera actually moved since the last press, so
                        // FacilityClickHandler can suppress FacilityClicked on release.
                        // See FacilityClickHandler's multi-instance reset contract.
                        interaction?.SetCameraMovedSincePress(true);
                    }
                }

                if (Mouse.current.leftButton.wasReleasedThisFrame)
                {
                    isDragPanning = false;
                }
            }

            // ── Single-finger touch drag ─────────────────────────────────────────────────
            // 2-finger pinch is handled separately in HandlePinchZoom.
            // activeTouchCount == 1 ensures we do not compete with a pinch gesture.
            if (Touchscreen.current != null && activeTouchCount == 1)
            {
                // Again, find by press.isPressed — NOT touches[0] — to skip stale slots.
                TouchControl singleTouch = null;
                foreach (var t in Touchscreen.current.touches)
                {
                    if (t.press.isPressed)
                    {
                        singleTouch = t;
                        break;
                    }
                }

                if (singleTouch != null)
                {
                    var phase = singleTouch.phase.ReadValue();

                    Vector2 touchPos = singleTouch.position.ReadValue();
                    if (phase == UnityEngine.InputSystem.TouchPhase.Began
                        && !(interaction != null && interaction.IsPointerDownOnBottomTray.Value)
                        && !UIToolkitHitTest.IsPointerOverUIToolkit(touchPos))
                    {
                        dragPanOrigin = touchPos;
                        isDragPanning = true;
                    }
                    else if (isDragPanning && phase == UnityEngine.InputSystem.TouchPhase.Moved)
                    {
                        Vector2 current = singleTouch.position.ReadValue();
                        Vector2 delta = current - dragPanOrigin;
                        if (delta.sqrMagnitude > dragThreshold)
                        {
                            transform.position -= (Vector3)(delta * dragPanSpeed);
                            dragPanOrigin = current;
                            userHasPanned = true;
                            interaction?.SetCameraMovedSincePress(true);
                        }
                    }
                    else if (phase == UnityEngine.InputSystem.TouchPhase.Ended
                        || phase == UnityEngine.InputSystem.TouchPhase.Canceled)
                    {
                        isDragPanning = false;
                    }
                }
            }

            // ── Reliable drag-pan release (state-based, mirrors OceanCamera) ─────────────
            // A single-finger lift drops activeTouchCount to 0 on the release frame, which both
            // fails the touch branch's `activeTouchCount == 1` guard AND leaves no pressed-touch
            // slot to read the Ended phase from — so that branch's own `isDragPanning = false`
            // never executes and the flag STICKS true. A stuck flag makes the touch branch's
            // `isDragPanning && Moved` pan on EVERY later touch, including over UI (the over-UI
            // check only SETS the flag at Began, it never clears an already-true one). That is
            // the "every Homestead UI touch pans the world" bug. OceanCamera never hit it because
            // it detects release by pointer STATE, not by the Ended phase event; do the same here.
            //
            // The mouse-not-pressed condition is load-bearing: on desktop activeTouchCount is
            // ALWAYS 0, so a bare `activeTouchCount == 0` reset would cancel an in-progress mouse
            // drag every frame. Excluding the held mouse button leaves mouse drag to its own
            // wasReleasedThisFrame reset above while still clearing a stuck touch gesture.
            if (isDragPanning && activeTouchCount == 0
                && (Mouse.current == null || !Mouse.current.leftButton.isPressed))
            {
                isDragPanning = false;
            }
        }
    }
}
