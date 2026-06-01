using FS1.Core.Ocean;
using UnityEngine;
using UnityEngine.UI;

namespace FS1.Game.Ocean
{
    /// <summary>
    /// Renders the player ship as a single top-down sprite that rotates based on
    /// the ship's continuous visual heading (from movement delta).
    /// Adds a subtle vertical bob for idle-life motion.
    /// </summary>
    public sealed class ShipRenderer : MonoBehaviour
    {
        private const float BobFrequency = 1.8f;
        private const float BobAmplitudePx = 2.5f;
        private const float RotationSmoothing = 10f;

        [SerializeField]
        private RawImage display;

        private ShipController ship;
        private OceanCamera oceanCamera;
        private Texture2D shipSprite;
        private float currentAngleDeg;

        // Sprite displayed at ~2x2 tiles (128x128) before zoom scaling.
        private const int SpriteSize = 2 * OceanCoordConverter.TileSize;

        public void Init(ShipController shipController, OceanCamera cam, Texture2D spriteTex)
        {
            ship = shipController;
            oceanCamera = cam;
            shipSprite = spriteTex;

            display.texture = shipSprite;

            // Center pivot so rotation pivots on the ship center.
            display.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            display.rectTransform.anchorMin = Vector2.zero;
            display.rectTransform.anchorMax = Vector2.zero;
        }

        private void LateUpdate()
        {
            if (ship == null || shipSprite == null) return;

            float zoom = oceanCamera.ZoomScale;
            float dispW = SpriteSize * zoom;
            float dispH = SpriteSize * zoom;

            Vector2 screenBottomLeft = OceanCoordConverter.WorldToScreen(
                ship.Position.x, ship.Position.y,
                oceanCamera.CameraWorldPos,
                oceanCamera.ScreenH, zoom);

            // Shift so sprite center aligns to the ship's 2x1 tile footprint center.
            float footprintW = ShipController.Width * OceanCoordConverter.TileSize * zoom;
            float footprintH = ShipController.Height * OceanCoordConverter.TileSize * zoom;
            float centerX = screenBottomLeft.x + footprintW * 0.5f;
            float centerY = screenBottomLeft.y + footprintH * 0.5f;

            float bob = Mathf.Sin(Time.time * BobFrequency) * BobAmplitudePx;

            var rt = display.rectTransform;
            rt.sizeDelta = new Vector2(dispW, dispH);
            rt.anchoredPosition = new Vector2(centerX, centerY + bob);

            // Smooth rotation: Unity Z rotation is CCW; visualHeadingDeg is CW (0=N, 90=E).
            currentAngleDeg = Mathf.LerpAngle(
                currentAngleDeg,
                ship.VisualHeadingDeg,
                RotationSmoothing * Time.deltaTime);
            rt.localRotation = Quaternion.Euler(0f, 0f, -currentAngleDeg);
        }

        private void OnDestroy()
        {
            // shipSprite is owned by OceanSceneManager/Resources; do not destroy.
        }
    }
}
