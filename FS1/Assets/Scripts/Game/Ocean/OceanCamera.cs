using System;
using FS1.Game.Camera;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace FS1.Game.Ocean
{
    public sealed class OceanCamera : MonoBehaviour, ICameraController
    {
        private ShipController ship;
        private float screenW;
        private float screenH;
        private float zoomScale = 1f;
        private float minZoom = 0.5f;
        private float maxZoom = 4f;
        private Vector2 panOffset;

        private bool isDragging;
        private bool dragInputLocked;
        private Vector2 dragStartScreenPos;
        private Vector2 dragStartPanOffset;

        public event Action<Vector2> OnWorldTileClicked;

        public Vector2 CameraWorldPos { get; private set; }

        // Legacy: previous indexTex-based renderer used this to position the output
        // RawImage with sub-pixel accuracy. The current screen-space shader ignores
        // it (fractional camera position flows straight into the fragment program).
        // Kept populated for IWorldRenderer.Render backward compatibility.
        public Vector2 SubPixelOffset { get; private set; }
        public float ZoomScale => zoomScale;
        public Vector3 Position => new Vector3(CameraWorldPos.x, CameraWorldPos.y, 0f);
        public float ScreenW => screenW;
        public float ScreenH => screenH;
        public float ViewW => screenW / (OceanCoordConverter.TileSize * zoomScale);
        public float ViewH => screenH / (OceanCoordConverter.TileSize * zoomScale);

        public void Init(ShipController shipController, float minZoomValue, float maxZoomValue)
        {
            ship = shipController;
            minZoom = minZoomValue;
            maxZoom = maxZoomValue;
            RefreshScreenDimensions();
        }

        public void ResetPan()
        {
            panOffset = Vector2.zero;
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

            // Scroll zoom (centered on ship position)
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f)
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
                    isDragging = true;

                if (isDragging)
                {
                    Vector2 delta = currentPos - dragStartScreenPos;
                    float ts = OceanCoordConverter.TileSize * zoomScale;
                    panOffset = dragStartPanOffset + new Vector2(-delta.x / ts, delta.y / ts);
                }
            }
        }

        private void UpdateCameraPosition()
        {
            float cx = ship.Position.x + ShipController.Width / 2f - ViewW / 2f + panOffset.x;
            float cy = ship.Position.y + ShipController.Height / 2f - ViewH / 2f + panOffset.y;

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
