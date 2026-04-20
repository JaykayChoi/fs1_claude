// =============================================================================
// ARCHIVED — QuarterView (isometric, 2:1 diamond grid) variant.
//
// This file is the QV counterpart of ConsoleCommandGridOverlay.cs. It is preserved
// only as a frozen fallback for the legacy isometric scene (MainSceneQV.unity).
//
// DO NOT extend, refactor, or add features here. All new development happens
// on the TopDown variant. If you find a shared-logic bug that exists in both,
// patch the TopDown file and port the minimal fix here — keep this path quiet.
//
// Attached via [System.Obsolete] + #pragma warning disable 618 at the class.
// See .omc/plans/topdown-restoration-plan.md and .claude/memory/tile_grid_system.md.
// =============================================================================

#pragma warning disable 618
using UnityEngine;

namespace GameDebug
{
    /// <summary>
    /// Iso-aware grid overlay helper for the QuarterView scene.
    /// ConsoleCommand finds this via FindFirstObjectByType and calls Draw().
    /// </summary>
    [System.Obsolete("QuarterView is archived — do not extend. Modify the TopDown counterpart instead.", error: false)]
    public sealed class ConsoleCommandGridOverlayQV : MonoBehaviour
    {
        private GameObject overlayGo;

        /// <summary>
        /// Draws an isometric diamond grid overlay covering mapW x mapH tiles.
        /// Uses grid.CellToWorld to compute iso world positions for each line.
        /// Emits a log line so ConsoleCommand can confirm the iso path ran.
        /// </summary>
        public void Draw(int mapW, int mapH, float halfW, float halfH, Grid grid)
        {
            Destroy();

            overlayGo = new GameObject("DebugGridOverlay");

            DrawIsometricGrid(mapW, mapH, (int)halfW, (int)halfH, grid);

            Debug.Log("[ConsoleCommandGridOverlayQV] Isometric grid overlay drawn.");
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

        private void DrawIsometricGrid(
            int mapW, int mapH, int halfW, int halfH, Grid grid)
        {
            // Two sets of parallel diagonal lines form the diamond grid.
            // Set 1: lines along grid X-axis (constant Y rows)
            for (int y = 0; y <= mapH; y++)
            {
                Vector3 start = grid.CellToWorld(new Vector3Int(-halfW, y - halfH, 0));
                Vector3 end = grid.CellToWorld(new Vector3Int(mapW - halfW, y - halfH, 0));
                CreateGridLine(start, end);
            }

            // Set 2: lines along grid Y-axis (constant X columns)
            for (int x = 0; x <= mapW; x++)
            {
                Vector3 start = grid.CellToWorld(new Vector3Int(x - halfW, -halfH, 0));
                Vector3 end = grid.CellToWorld(new Vector3Int(x - halfW, mapH - halfH, 0));
                CreateGridLine(start, end);
            }
        }

        private void CreateGridLine(Vector3 start, Vector3 end)
        {
            var lineGo = new GameObject("GridLine");
            lineGo.transform.SetParent(overlayGo.transform);
            var lr = lineGo.AddComponent<LineRenderer>();
            lr.material = new Material(Shader.Find("Sprites/Default"));
            lr.startColor = new Color(1f, 1f, 1f, 0.15f);
            lr.endColor = new Color(1f, 1f, 1f, 0.15f);
            lr.startWidth = 0.02f;
            lr.endWidth = 0.02f;
            lr.sortingLayerName = "Objects";
            lr.sortingOrder = 9999;
            lr.positionCount = 2;
            lr.SetPositions(new[] { start, end });
        }
    }
}
