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

            foreach (var (rect, _, entry) in markers)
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
                }
            }
        }
    }
}
