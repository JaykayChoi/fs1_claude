using System;
using System.Collections.Generic;
using FS1.Core.Ocean;
using FS1.Core.UI;
using FS1.Game.Camera;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace FS1.Game.Ocean
{
    // Top-down camera for the Ocean scene: tracks the ship, pans/zooms on user
    // input, and exposes CameraWorldPos (fractional top-left viewport tile) as
    // the single source ShaderRenderer and OceanCoordConverter.WorldToScreen
    // consume to place everything else on screen. Two mutually-exclusive
    // detach states can override the ship anchor: absoluteCameraMode (tray
    // port navigation via CenterPortAt) and a cleared CameraAutoFollow (user
    // drag) — only ResetToShipFollow / ResetPan restore ship-anchored follow.
    // ZoomScale is clamped to [minZoom, maxZoom] as passed in via Init (backed
    // by GameConfig.MinZoom/MaxZoom); zoom always re-anchors on the screen-
    // centre world point, never the viewport corner. Drag/pan and world-click
    // resolution run off a single unified primary pointer (mouse or one
    // finger) so both device families share one code path.
    public sealed class OceanCamera : MonoBehaviour
    {
        // Per-frame multiplicative pinch step factor for the Ocean camera. The pinch delta is a
        // raw pixel-distance change, so the step is zoomScale *= (1 + delta * OceanPinchFactor):
        // ~tens of px per frame at 0.005 gives a perceptible-but-not-violent zoom. The discrete
        // wheel branch keeps its own 1.1/0.9 notch. Asserted by RunCameraZoomInputDiagnostics;
        // final feel tuned on-device. Public so the diagnostic can verify the exact value.
        public const float OceanPinchFactor = 0.005f;

        private ShipController ship;
        private float screenW;
        private float screenH;
        private float zoomScale = 1f;
        private float initialZoomScale = 1f;
        private float minZoom = 0.5f;
        private float maxZoom = 4f;
        private Vector2 panOffset;

        // Absolute-camera mode: while true, the camera ignores the ship anchor and
        // sits at `absoluteCameraPos`. Entered by CenterPortAt (tray-driven port
        // navigation) so the camera stays framed on the target port even as the
        // ship sails toward it. Cleared by ResetPan() (world clicks, marker clicks).
        // Drag input shifts `absoluteCameraPos` instead of `panOffset` while in this
        // mode, so user drags are preserved across frames.
        private bool absoluteCameraMode;
        private Vector2 absoluteCameraPos;

        private bool isDragging;
        private bool dragInputLocked;
        private Vector2 dragStartScreenPos;
        private Vector2 dragStartPanOffset;
        private Vector2 dragStartAbsolutePos;

        // Pinch carry-over for the shared CameraZoomInput helper.
        private CameraZoomInput.PinchState pinchState;

        // Unified primary-pointer press-edge tracking (mouse OR single-finger touch). Manual edge
        // detection (vs reading touch phases) reliably fires the release/world-click even on the
        // frame a finger lifts, where press.isPressed is already false.
        private bool pointerWasDown;
        private Vector2 lastPointerPos;

        // Reused buffers for the over-port-marker UGUI raycast (no per-press GC).
        private PointerEventData pointerEventData;
        private readonly List<RaycastResult> raycastResults = new List<RaycastResult>();

        public event Action<Vector2> OnWorldTileClicked;

        public Vector2 CameraWorldPos { get; private set; }

        // Follow policy:
        //   true  → camera tracks the ship (used on scene entry and after
        //           an explicit ResetToShipFollow call).
        //   false → camera is detached; user-drag has paused follow. The
        //           detach point is captured into absoluteCameraPos at the
        //           moment the drag is recognised. Cleared only by scene
        //           reload (ResetToShipFollow), never by clicking.
        public bool CameraAutoFollow { get; private set; } = true;

        // Legacy: previous indexTex-based renderer used this to position the output
        // RawImage with sub-pixel accuracy. The current screen-space shader ignores
        // it (fractional camera position flows straight into the fragment program).
        // Kept populated for IWorldRenderer.Render backward compatibility.
        public Vector2 SubPixelOffset { get; private set; }
        public float ZoomScale => zoomScale;
        public float ScreenW => screenW;
        public float ScreenH => screenH;
        public float ViewW => screenW / (OceanCoordConverter.TileSize * zoomScale);
        public float ViewH => screenH / (OceanCoordConverter.TileSize * zoomScale);

        public void Init(ShipController shipController, float minZoomValue, float maxZoomValue)
        {
            ship = shipController;
            minZoom = minZoomValue;
            maxZoom = maxZoomValue;
            initialZoomScale = zoomScale;
            absoluteCameraMode = false;
            absoluteCameraPos = Vector2.zero;
            panOffset = Vector2.zero;
            CameraAutoFollow = true;
            RefreshScreenDimensions();
        }

        public void ResetPan()
        {
            panOffset = Vector2.zero;
            absoluteCameraMode = false;
        }

        // Restores follow-the-ship mode after scene entry / fleet seed. Also
        // clears tray-driven absolute mode and any user-drag pan so the next
        // frame starts from a clean ship-anchored camera.
        public void ResetToShipFollow()
        {
            CameraAutoFollow = true;
            absoluteCameraMode = false;
            panOffset = Vector2.zero;
        }

        /// <summary>
        /// Frames the camera so that the given world-tile position appears at a
        /// configurable horizontal fraction of the screen (default 92 % from left)
        /// and vertically centred. Useful for the port-list tray which occupies the
        /// left side of the screen and needs clear sea on the right.
        /// </summary>
        public void CenterPortAt(Vector2 portWorldTile, float horizontalFraction = 0.92f)
        {
            // Restore the scene-initial zoom so port framing is predictable
            // regardless of any user scroll-zoom done beforehand.
            zoomScale = initialZoomScale;

            float ts = OceanCoordConverter.TileSize * zoomScale;
            float sx = screenW * horizontalFraction;
            float sy = screenH * 0.5f;
            float tilesFromLeft = sx / ts;
            float tilesFromTop = (screenH - sy) / ts;

            float targetCx = portWorldTile.x - tilesFromLeft;
            float targetCy = portWorldTile.y - tilesFromTop;

            // Enter absolute-camera mode: detach from ship so the camera stays at
            // the framed port instead of drifting as the ship sails toward it.
            absoluteCameraMode = true;
            absoluteCameraPos = new Vector2(targetCx, targetCy);
        }

        private void LateUpdate()
        {
            if (ship == null) return;
            RefreshScreenDimensions();
            HandleInput();
            UpdateCameraPosition();
        }

        private void HandleInput()
        {
            // Zoom (mouse wheel + two-finger pinch) runs FIRST and independent of the pointer
            // resolution below: on a pure-touch Android device Mouse.current is null while
            // Touchscreen.current still drives pinch.
            HandleZoom();

            HandlePointerDrag();
        }

        // Drag/pan + world-click for the camera, driven by a UNIFIED primary pointer:
        // single-finger touch on device (Mouse.current is null on a real phone — the prior
        // mouse-only path was why drag was dead on Android) or the mouse in the editor. Two-finger
        // gestures are pinch-only (handled in HandleZoom) and suppress drag.
        private void HandlePointerDrag()
        {
            // Resolve the primary single-finger touch, if any, by press.isPressed (skips stale
            // Ended-phase slots — see CameraZoomInput pitfalls).
            int activeTouches = 0;
            UnityEngine.InputSystem.Controls.TouchControl primaryTouch = null;
            if (Touchscreen.current != null)
            {
                foreach (var t in Touchscreen.current.touches)
                {
                    if (!t.press.isPressed)
                    {
                        continue;
                    }

                    activeTouches++;
                    if (primaryTouch == null)
                    {
                        primaryTouch = t;
                    }
                }
            }

            // Two or more fingers => pinch zoom only. Cancel any in-progress drag/click so a pinch
            // never pans, and clear the press latch so lifting back to one finger does not fire a
            // world click.
            if (activeTouches >= 2)
            {
                isDragging = false;
                dragInputLocked = false;
                pointerWasDown = false;
                return;
            }

            // Resolve a single "is the primary pointer down, and where" from touch or mouse.
            bool isDown;
            Vector2 pointerPos;
            if (activeTouches == 1)
            {
                isDown = true;
                pointerPos = primaryTouch.position.ReadValue();
            }
            else if (Mouse.current != null && Mouse.current.leftButton.isPressed)
            {
                isDown = true;
                pointerPos = Mouse.current.position.ReadValue();
            }
            else
            {
                isDown = false;
                pointerPos = Mouse.current != null ? Mouse.current.position.ReadValue() : lastPointerPos;
            }

            bool pressed = isDown && !pointerWasDown;
            bool released = !isDown && pointerWasDown;
            pointerWasDown = isDown;
            if (isDown)
            {
                lastPointerPos = pointerPos;
            }

            // Begin drag/click sequence
            if (pressed)
            {
                // Lock world-drag (and the release world-click) when the press is over UI:
                //   1. An actual port marker (UGUI, has its own click handler) — NOT the whole
                //      Canvas. OceanScene's Canvas has a GraphicRaycaster (for markers), so the old
                //      EventSystem.IsPointerOverGameObject() returned true everywhere and killed
                //      drag on device; IsPointerOverPortMarker filters to the marker only.
                //   2. Any open UI Toolkit panel — an open port/market popup's full-screen backdrop,
                //      a HUD button, etc. UI Toolkit lives on its own panel (NOT the UGUI raycast
                //      graph), so the marker raycast can't see it. Without this, dragging a popup's
                //      ScrollView also pans the ocean camera behind it. Mirrors how CameraFollow
                //      gates the Homestead camera via UIToolkitHitTest.
                // This drag/world-click gate LATCHES the over-UI decision here at press and holds it
                // for the whole drag (dragInputLocked), so a drag that begins on the world is never
                // blocked mid-gesture. The zoom gate (HandleZoom) instead re-checks every frame via
                // IsPrimaryPointerOverUI — intentionally asymmetric: wheel/pinch have no press edge
                // to latch, and re-checking is the safe side (blocks rather than leaks zoom). Don't
                // "unify" the two onto a press-latch — that would let a pinch over a popup leak zoom.
                if (IsPointerOverPortMarker(pointerPos)
                    || UIToolkitHitTest.IsPointerOverUIToolkit(pointerPos))
                {
                    dragInputLocked = true;
                }
                else
                {
                    dragInputLocked = false;
                    dragStartScreenPos = pointerPos;
                    dragStartPanOffset = panOffset;
                    dragStartAbsolutePos = absoluteCameraPos;
                    isDragging = false;
                }
            }

            if (released)
            {
                if (!dragInputLocked && !isDragging)
                {
                    Vector2 worldPos = ScreenToWorld(dragStartScreenPos);
                    OnWorldTileClicked?.Invoke(worldPos);
                }
                isDragging = false;
                dragInputLocked = false;
                return;
            }

            if (dragInputLocked) return;

            if (isDown)
            {
                Vector2 currentPos = pointerPos;
                if (!isDragging && Vector2.Distance(currentPos, dragStartScreenPos) >= 5f)
                {
                    isDragging = true;

                    // First-frame drag-off transition: detach the camera from
                    // the ship anchor and capture the current world position
                    // so subsequent drag deltas accumulate from where the
                    // camera is right now, not from (0,0). Skip when already
                    // in tray-absolute mode — that path captured its anchor
                    // via CenterPortAt and exits via ResetPan.
                    if (CameraAutoFollow && !absoluteCameraMode)
                    {
                        absoluteCameraPos = CameraWorldPos;
                        dragStartAbsolutePos = CameraWorldPos;
                        CameraAutoFollow = false;
                    }
                }

                if (isDragging)
                {
                    Vector2 delta = currentPos - dragStartScreenPos;
                    float ts = OceanCoordConverter.TileSize * zoomScale;
                    Vector2 worldDelta = new Vector2(-delta.x / ts, delta.y / ts);
                    // After the drag-off transition above, CameraAutoFollow is
                    // false, so any drag (tray-absolute or user-drag) uses the
                    // absolute branch. The ship-relative panOffset branch is
                    // unreachable here in normal flow — kept as defensive code
                    // for the edge case where Init's `CameraAutoFollow = true`
                    // is set but a drag is somehow processed in the same frame.
                    if (absoluteCameraMode || !CameraAutoFollow)
                    {
                        Vector2 next = dragStartAbsolutePos + worldDelta;
                        // Clamp Y and wrap X so accumulated drag past the world
                        // bounds doesn't leave a "dead zone" the user must
                        // drag back through before the camera responds again.
                        next.y = Mathf.Clamp(next.y, 0f, WorldTilemapData.Rows - ViewH);
                        next.x = ((next.x % WorldTilemapData.Columns)
                            + WorldTilemapData.Columns) % WorldTilemapData.Columns;
                        absoluteCameraPos = next;
                    }
                    else
                    {
                        panOffset = dragStartPanOffset + worldDelta;
                    }
                }
            }
        }

        // Wheel + pinch zoom via the shared CameraZoomInput helper. Suppressed only when the
        // pointer is over an actual port marker (not the whole Canvas). ReadPinchDelta is called
        // every frame so its baseline stays fresh; application is gated by overMarker.
        private void HandleZoom()
        {
            // Capture the viewport extent BEFORE the zoom so we can re-anchor afterwards.
            // ViewW/ViewH are derived from zoomScale, so they must be read before it mutates.
            // Why this matters: in absolute-camera mode `absoluteCameraPos` is the viewport's
            // TOP-LEFT tile (see UpdateCameraPosition), held fixed across zoom — so a naive zoom
            // scales the world around the top-left CORNER, sliding everything toward it. To match
            // HomesteadScene (orthographic zoom keeps the camera transform put, i.e. the SCREEN
            // CENTRE world point stays fixed) we shift the top-left by half the change in view
            // size, which pins the centre tile in place.
            float oldViewW = ViewW;
            float oldViewH = ViewH;

            // Read both zoom inputs up front. ReadPinchDelta MUST run every frame regardless of
            // anything else — it latches the two-finger baseline distance, so skipping it would
            // make the next pinch jump (see CameraZoomInput pitfall [3]). ReadWheel is a pure read.
            float wheel = CameraZoomInput.ReadWheel();
            float pinchDelta = CameraZoomInput.ReadPinchDelta(ref pinchState);

            bool hasWheel = Mathf.Abs(wheel) > 0.01f;
            bool hasPinch = pinchDelta != 0f;

            // Only consult the marker raycast and the UI hit-test when there is actual zoom input
            // to suppress. Both were previously computed every Ocean frame even with no wheel /
            // pinch; the UI hit-test in particular is the client's one systemic per-frame
            // allocation source (see UIToolkitHitTest). No input → nothing to suppress → skip them.
            bool hasZoomInput = hasWheel || hasPinch;
            bool overMarker = hasZoomInput
                && Mouse.current != null
                && IsPointerOverPortMarker(Mouse.current.position.ReadValue());
            // Suppress zoom when the pointer is over a UI Toolkit panel (an open popup's
            // full-screen backdrop, a HUD button, etc.) so wheel / pinch over a popup never
            // zooms the ocean behind it. Same gate the drag path uses; see HandlePointerDrag.
            bool overUi = hasZoomInput && IsPrimaryPointerOverUI();

            if (!overMarker && !overUi && hasWheel)
            {
                // Discrete notch per wheel tick (sign only) — preserves prior behavior.
                zoomScale = Mathf.Clamp(zoomScale * (wheel > 0f ? 1.1f : 0.9f), minZoom, maxZoom);
            }

            if (!overMarker && !overUi && hasPinch)
            {
                // Continuous multiplicative step from the raw pinch-distance delta.
                zoomScale = Mathf.Clamp(
                    zoomScale * (1f + pinchDelta * OceanPinchFactor), minZoom, maxZoom);
            }

            // Re-anchor the camera so the screen-centre world point is preserved across the zoom.
            // Only the absolute branch needs this: in auto-follow the view centre is
            // `ship + panOffset`, which UpdateCameraPosition keeps zoom-independent by subtracting
            // ViewW/2 every frame. When the zoom was clamped or there was no input, ViewW/ViewH are
            // unchanged so the shift is exactly zero — no special-casing needed. The Y-clamp / X-wrap
            // mirror the drag path (HandlePointerDrag) so absoluteCameraPos stays in the same canonical
            // wrapped/clamped range UpdateCameraPosition uses; it stays in range as long as the
            // viewport is no taller than the world (Rows >= ViewH), which holds at every supported zoom.
            if (absoluteCameraMode || !CameraAutoFollow)
            {
                Vector2 next = ReanchorTopLeftForZoom(
                    absoluteCameraPos, oldViewW, oldViewH, ViewW, ViewH);
                next.y = Mathf.Clamp(next.y, 0f, WorldTilemapData.Rows - ViewH);
                next.x = ((next.x % WorldTilemapData.Columns)
                    + WorldTilemapData.Columns) % WorldTilemapData.Columns;
                absoluteCameraPos = next;
            }
        }

        /// <summary>
        /// Pure, device-free re-anchor math (unit-testable). Given the viewport's current TOP-LEFT
        /// world tile and how the view extent changes from old(W,H) to new(W,H) across a zoom step,
        /// returns the new top-left that keeps the SCREEN-CENTRE world point fixed. Derivation:
        /// centre = topLeft + view/2, so holding centre constant gives
        /// topLeft_new = topLeft_old + (oldView - newView)/2. A no-op zoom (old == new) returns the
        /// input unchanged. Extracted so RunCameraZoomInputDiagnostics can guard the sign/half-factor
        /// without a Unity scene; the Y-clamp / X-wrap stay at the call site (they need live bounds).
        /// </summary>
        public static Vector2 ReanchorTopLeftForZoom(
            Vector2 topLeft, float oldViewW, float oldViewH, float newViewW, float newViewH)
        {
            return new Vector2(
                topLeft.x + (oldViewW - newViewW) * 0.5f,
                topLeft.y + (oldViewH - newViewH) * 0.5f);
        }

        // True when the active pointer (mouse, or any pressed finger) sits over a UI Toolkit
        // panel — an open popup's full-screen backdrop, a HUD button, etc. Used by HandleZoom to
        // suppress wheel/pinch over UI. UI Toolkit lives on its own panel (NOT the UGUI raycast
        // graph), so IsPointerOverPortMarker can't see it. Checks every pressed touch because a
        // pinch is two-finger and either finger over the popup should still block the zoom.
        private bool IsPrimaryPointerOverUI()
        {
            if (Mouse.current != null
                && UIToolkitHitTest.IsPointerOverUIToolkit(Mouse.current.position.ReadValue()))
            {
                return true;
            }

            if (Touchscreen.current != null)
            {
                foreach (var t in Touchscreen.current.touches)
                {
                    if (t.press.isPressed
                        && UIToolkitHitTest.IsPointerOverUIToolkit(t.position.ReadValue()))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        // True only when the screen position is over an actual PortMarker (a UGUI element with a
        // PortMarkerClickHandler). Uses RaycastAll filtered to the handler component — the marker's
        // raycastable graphic may be a label/icon CHILD, so walk up via GetComponentInParent.
        // Reuses pooled PointerEventData + results list to avoid per-press GC.
        private bool IsPointerOverPortMarker(Vector2 screenPos)
        {
            if (EventSystem.current == null)
            {
                return false;
            }

            if (pointerEventData == null)
            {
                pointerEventData = new PointerEventData(EventSystem.current);
            }

            pointerEventData.position = screenPos;
            raycastResults.Clear();
            EventSystem.current.RaycastAll(pointerEventData, raycastResults);

            for (int i = 0; i < raycastResults.Count; i++)
            {
                GameObject hit = raycastResults[i].gameObject;
                if (hit != null && hit.GetComponentInParent<PortMarkerClickHandler>() != null)
                {
                    return true;
                }
            }

            return false;
        }

        private void UpdateCameraPosition()
        {
            float cx;
            float cy;
            // Ship-relative anchor is used only while both flags allow it:
            // CameraAutoFollow is the user-drag detach switch (cleared on the
            // first drag frame), absoluteCameraMode is the tray detach switch
            // (cleared on the next ResetPan).
            if (CameraAutoFollow && !absoluteCameraMode)
            {
                cx = ship.Position.x + ShipController.Width / 2f - ViewW / 2f + panOffset.x;
                cy = ship.Position.y + ShipController.Height / 2f - ViewH / 2f + panOffset.y;
            }
            else
            {
                cx = absoluteCameraPos.x;
                cy = absoluteCameraPos.y;
            }

            cy = Mathf.Clamp(cy, 0f, WorldTilemapData.Rows - ViewH);
            cx = ((cx % WorldTilemapData.Columns) + WorldTilemapData.Columns) % WorldTilemapData.Columns;

            CameraWorldPos = new Vector2(cx, cy);
            SubPixelOffset = new Vector2(
                (cx % 1f) * OceanCoordConverter.TileSize,
                (cy % 1f) * OceanCoordConverter.TileSize);
        }

        /// <summary>
        /// Inverse of OceanCoordConverter.WorldToScreen. CameraWorldPos is fractional,
        /// so the sub-pixel offset is already implicit — do not add it again.
        /// </summary>
        public Vector2 ScreenToWorld(Vector2 screenPos)
        {
            float ts = OceanCoordConverter.TileSize * zoomScale;
            float worldX = CameraWorldPos.x + screenPos.x / ts;
            float worldY = CameraWorldPos.y + (screenH - screenPos.y) / ts;
            return new Vector2(worldX, worldY);
        }

        private void RefreshScreenDimensions()
        {
            screenW = Screen.width;
            screenH = Screen.height;
        }
    }
}
