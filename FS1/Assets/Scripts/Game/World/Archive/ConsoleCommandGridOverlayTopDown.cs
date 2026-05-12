using UnityEngine;

namespace GameDebug
{
    /// <summary>
    /// Rectangle-only grid overlay helper for the TopDown scene.
    /// ConsoleCommand finds this via FindFirstObjectByType and calls Draw().
    /// </summary>
    [System.Obsolete("TopDown view is archived - do not extend.", error: false)]
    public sealed class ConsoleCommandGridOverlayTopDown : MonoBehaviour
    {
        private GameObject overlayGo;

        /// <summary>
        /// Draws a rectangular axis-aligned grid overlay covering mapW x mapH tiles.
        /// The grid parameter is accepted for interface parity but not used —
        /// rectangle layout world positions are computed directly.
        /// Emits a log line so ConsoleCommand can confirm the rectangle path ran.
        /// </summary>
        public void Draw(int mapW, int mapH, float halfW, float halfH, Grid grid)
        {
            Destroy();

            overlayGo = new GameObject("DebugGridOverlay");

            DrawRectangleGrid(mapW, mapH, (int)halfW, (int)halfH);

            Debug.Log("[ConsoleCommandGridOverlayTopDown] Rectangle grid overlay drawn.");
        }

        /// <summary>
        /// Destroys the overlay if it exists.
        /// </summary>
        public void Destroy()
        {
            if (overlayGo != null)
            {
                Object.Destroy(overlayGo);
                overlayGo = null;
            }
        }

        /// <summary>
        /// Returns true if the overlay is currently visible.
        /// </summary>
        public bool IsActive => overlayGo != null;

        private void DrawRectangleGrid(
            int mapW, int mapH, int halfW, int halfH)
        {
            var lr = overlayGo.AddComponent<LineRenderer>();
            lr.material = new Material(Shader.Find("Sprites/Default"));
            lr.startColor = new Color(1f, 1f, 1f, 0.15f);
            lr.endColor = new Color(1f, 1f, 1f, 0.15f);
            lr.startWidth = 0.02f;
            lr.endWidth = 0.02f;
            lr.sortingLayerName = "Objects";
            lr.sortingOrder = 9999;

            var positions = new System.Collections.Generic.List<Vector3>();
            float minX = -halfW;
            float maxX = mapW - halfW;
            float minY = -halfH;
            float maxY = mapH - halfH;

            for (int y = 0; y <= mapH; y++)
            {
                float wy = y - halfH;
                if (y % 2 == 0)
                {
                    positions.Add(new Vector3(minX, wy, 0));
                    positions.Add(new Vector3(maxX, wy, 0));
                }
                else
                {
                    positions.Add(new Vector3(maxX, wy, 0));
                    positions.Add(new Vector3(minX, wy, 0));
                }
            }

            for (int x = 0; x <= mapW; x++)
            {
                float wx = x - halfW;
                if (x % 2 == 0)
                {
                    positions.Add(new Vector3(wx, minY, 0));
                    positions.Add(new Vector3(wx, maxY, 0));
                }
                else
                {
                    positions.Add(new Vector3(wx, maxY, 0));
                    positions.Add(new Vector3(wx, minY, 0));
                }
            }

            lr.positionCount = positions.Count;
            lr.SetPositions(positions.ToArray());
        }
    }
}
