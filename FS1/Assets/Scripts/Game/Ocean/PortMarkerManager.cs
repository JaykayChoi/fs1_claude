using System.Collections.Generic;
using FS1.Game.Ocean.Data;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace FS1.Game.Ocean
{
    public sealed class PortMarkerManager : MonoBehaviour
    {
        [SerializeField]
        private PortDatabase portDatabase;

        [SerializeField]
        private GameObject markerPrefab;

        [SerializeField]
        private RectTransform markerContainer;

        private OceanCamera oceanCamera;
        private readonly List<(RectTransform rect, TMP_Text label, PortEntry entry)> markers
            = new List<(RectTransform, TMP_Text, PortEntry)>();

        private const float MarkerSize = 16f;

        public void Init(OceanCamera cam, PortDatabase db)
        {
            oceanCamera = cam;
            portDatabase = db;
            BuildMarkers();
        }

        private void BuildMarkers()
        {
            foreach (var port in portDatabase.ports)
            {
                var go = Instantiate(markerPrefab, markerContainer);
                go.name = "port";

                var rect = go.GetComponent<RectTransform>();
                var label = go.GetComponentInChildren<TMP_Text>();
                if (label != null) label.text = port.name;
                markers.Add((rect, label, port));
            }
        }

        private void LateUpdate()
        {
            if (oceanCamera == null) return;
            float screenW = oceanCamera.ScreenW;
            float screenH = oceanCamera.ScreenH;
            float zoom = oceanCamera.ZoomScale;
            Vector2 camPos = oceanCamera.CameraWorldPos;

            foreach (var (rect, _, entry) in markers)
            {
                Vector2 screenPos = OceanCoordConverter.WorldToScreen(
                    entry.worldX, entry.worldY, camPos, screenH, zoom);

                bool inView = screenPos.x >= -MarkerSize && screenPos.x <= screenW + MarkerSize
                           && screenPos.y >= -MarkerSize && screenPos.y <= screenH + MarkerSize;

                rect.gameObject.SetActive(inView);
                if (inView) rect.anchoredPosition = screenPos;
            }
        }
    }
}
