using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Core.Ocean;
using TMPro;
using UnityEngine;

namespace FS1.Game.Ocean
{
    public sealed class PortMarkerManager : MonoBehaviour
    {
        public event Action<CmsPortRow, bool> PortClicked;

        [SerializeField]
        private GameObject markerPrefab;

        [SerializeField]
        private RectTransform markerContainer;

        // Marker occupies roughly this many world tiles on screen (icon sprite is
        // ~2x2 tiles of art). Scaling by zoom keeps it visually grounded to the map.
        private const float BaseMarkerSizeTiles = 2f;

        // Floor on the on-screen pixel size so markers stay legible/clickable at
        // extreme zoom-out. Also doubles as the off-screen visibility margin.
        private const float MinMarkerSizePx = 16f;

        // Port-name label scaling reference. The canvas runs in Constant Pixel Size so
        // world-overlay POSITIONS stay pixel-true with the ocean shader (see
        // PixelViewportCanvasGuard). The icon is zoom-scaled and tile-locked, but the label
        // is fixed-size UI text — without compensation it would render at a constant pixel
        // size on every resolution and read as oversized on sub-1920 screens. We rescale the
        // label to track screen size against this reference, mirroring a Scale-With-Screen-Size
        // canvas at match 1.0 (height-match). These three values MUST be kept in lockstep with
        // Assets/Settings/DefaultPanelSettings.asset (referenceResolution + match): that panel
        // drives the rest of the game's UI Toolkit scaling, so if it is retuned without updating
        // these constants, port labels silently drift out of sync with all other UI at non-1920
        // resolutions. match 1.0 ties the factor purely to screen height (the game is landscape
        // with a 16:9 minimum, so locking to the design height keeps every device on the 1080
        // vertical layout); at any 1080-tall resolution the factor is exactly 1.
        private const float LabelReferenceWidth = 1920f;
        private const float LabelReferenceHeight = 1080f;
        private const float LabelMatchWidthOrHeight = 1.0f;

        private OceanCamera oceanCamera;
        private IReadOnlyList<CmsPortRow> ports;
        private readonly List<(RectTransform rect, TMP_Text label, CmsPortRow entry)> markers
            = new List<(RectTransform, TMP_Text, CmsPortRow)>();

        public void Init(OceanCamera cam, IReadOnlyList<CmsPortRow> ports)
        {
            oceanCamera = cam;
            this.ports = ports;
            BuildMarkers();
        }

        private void BuildMarkers()
        {
            foreach (var port in ports)
            {
                var go = Instantiate(markerPrefab, markerContainer);
                go.name = "port";

                var rect = go.GetComponent<RectTransform>();
                // Bottom-left anchor+pivot so anchoredPosition == screen bottom-left of
                // the port's tile; size grows upward/rightward from that reference.
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.zero;
                rect.pivot = Vector2.zero;

                var clickHandler = go.GetComponent<PortMarkerClickHandler>()
                                ?? go.AddComponent<PortMarkerClickHandler>();
                clickHandler.Bind(port, p => PortClicked?.Invoke(p, false));

                var label = go.GetComponentInChildren<TMP_Text>();
                if (label != null) label.text = port.Name;
                markers.Add((rect, label, port));
            }
        }

        public void RaisePortClicked(CmsPortRow port, bool fromTray = false)
        {
            if (port == null) return;
            PortClicked?.Invoke(port, fromTray);
        }

        private void LateUpdate()
        {
            if (oceanCamera == null) return;

            float screenW = oceanCamera.ScreenW;
            float screenH = oceanCamera.ScreenH;
            float zoom = oceanCamera.ZoomScale;
            Vector2 camPos = oceanCamera.CameraWorldPos;

            float markerSizePx = Mathf.Max(
                BaseMarkerSizeTiles * OceanCoordConverter.TileSize * zoom,
                MinMarkerSizePx);
            var markerSize = new Vector2(markerSizePx, markerSizePx);
            Vector3 labelScale = ComputeLabelScale(screenW, screenH);

            foreach (var (rect, label, entry) in markers)
            {
                Vector2 screenPos = OceanCoordConverter.WorldToScreen(
                    entry.PosX, entry.PosY, camPos, screenH, zoom);

                bool inView = screenPos.x >= -markerSizePx && screenPos.x <= screenW + markerSizePx
                           && screenPos.y >= -markerSizePx && screenPos.y <= screenH + markerSizePx;

                rect.gameObject.SetActive(inView);
                if (inView)
                {
                    rect.sizeDelta = markerSize;
                    rect.anchoredPosition = screenPos;
                    // Only write when the value actually differs (screen resized, or a marker
                    // re-entering view carrying a stale scale). Skipping the no-op assignment
                    // avoids dirtying every visible label's transform on every frame.
                    if (label != null && label.rectTransform.localScale != labelScale)
                    {
                        label.rectTransform.localScale = labelScale;
                    }
                }
            }
        }

        // Reproduces Unity's CanvasScaler "Scale With Screen Size" factor (ScreenMatchMode =
        // MatchWidthOrHeight) against the label reference resolution, so fixed-size label text
        // on this Constant-Pixel-Size canvas tracks screen size the way regular UI does.
        // screenW/screenH are clamped to >= 1: Screen.width/height can momentarily report 0
        // (e.g. window minimize/restore on some desktop targets), and Mathf.Log(0, 2) is
        // -Infinity. Mathf.Lerp does not clamp its operands, so an unclamped 0 would propagate
        // to a NaN scale and corrupt every label's RectTransform until a valid frame arrives.
        private static Vector3 ComputeLabelScale(float screenW, float screenH)
        {
            float w = Mathf.Max(screenW, 1f);
            float h = Mathf.Max(screenH, 1f);
            float logWidth = Mathf.Log(w / LabelReferenceWidth, 2f);
            float logHeight = Mathf.Log(h / LabelReferenceHeight, 2f);
            float weighted = Mathf.Lerp(logWidth, logHeight, LabelMatchWidthOrHeight);
            float scale = Mathf.Pow(2f, weighted);
            return new Vector3(scale, scale, 1f);
        }
    }
}
