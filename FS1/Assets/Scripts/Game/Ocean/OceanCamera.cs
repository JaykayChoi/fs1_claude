using System;
using FS1.Core.Ocean;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace FS1.Game.Ocean
{
    public sealed class OceanCamera : MonoBehaviour
    {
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
            var mouse = Mouse.current;
            if (mouse == null) return;

            // Scroll zoom (centered on ship position).
            // Suppress when the pointer is over UI so wheel scrolling inside HUD
            // panels (e.g. port-list tray) does not also zoom the world.
            float scroll = mouse.scroll.ReadValue().y;
            bool pointerOverUI = EventSystem.current != null
                && EventSystem.current.IsPointerOverGameObject();
            if (Mathf.Abs(scroll) > 0.01f && !pointerOverUI)
            {
                zoomScale = Mathf.Clamp(zoomScale * (scroll > 0f ? 1.1f : 0.9f), minZoom, maxZoom);
            }

            // Begin drag/click sequence
            if (mouse.leftButton.wasPressedThisFrame)
            {
                if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                {
                    dragInputLocked = true;
                }
                else
                {
                    dragInputLocked = false;
                    dragStartScreenPos = mouse.position.ReadValue();
                    dragStartPanOffset = panOffset;
                    dragStartAbsolutePos = absoluteCameraPos;
                    isDragging = false;
                }
            }

            if (mouse.leftButton.wasReleasedThisFrame)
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

            if (mouse.leftButton.isPressed)
            {
                Vector2 currentPos = mouse.position.ReadValue();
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
