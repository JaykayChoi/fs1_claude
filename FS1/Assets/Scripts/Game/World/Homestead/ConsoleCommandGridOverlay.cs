using System.Collections.Generic;
using UnityEngine;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// QV-active grid overlay. Draws iso-diamond cell outlines using a runtime
    /// Mesh with MeshTopology.Lines so the overlay is visible in both Scene and
    /// Game view. Cell range is +/- radius around the given center.
    /// </summary>
    /// <remarks>
    /// Shared by production gameplay (FacilityEditController shows it during
    /// facility edit mode) and the dev console (`grid` / `infotile` commands),
    /// which is why this class lives here and is NOT dev-gated like the rest of
    /// the console subsystem (DebugTools is stripped from release builds).
    /// </remarks>
    public sealed class ConsoleCommandGridOverlay : MonoBehaviour
    {
        private GameObject overlayGo;
        private GameObject highlightGo;
        private UnityEngine.Grid lastGrid;

        public bool IsActive => overlayGo != null;

        public void Draw(UnityEngine.Grid grid, int radius, Vector3Int center = default)
        {
            if (grid == null)
            {
                return;
            }

            Destroy();
            lastGrid = grid;

            overlayGo = new GameObject("DebugGridOverlay");
            overlayGo.transform.SetParent(transform, false);

            var verts = new List<Vector3>();
            var indices = new List<int>();

            float hx = grid.cellSize.x * 0.5f;
            float hy = grid.cellSize.y * 0.5f;

            for (int x = center.x - radius; x <= center.x + radius; x++)
            {
                for (int y = center.y - radius; y <= center.y + radius; y++)
                {
                    Vector3 c = grid.GetCellCenterWorld(new Vector3Int(x, y, 0));
                    int baseIdx = verts.Count;
                    verts.Add(c + new Vector3(0f, hy, 0f));   // top
                    verts.Add(c + new Vector3(hx, 0f, 0f));   // right
                    verts.Add(c + new Vector3(0f, -hy, 0f));  // bottom
                    verts.Add(c + new Vector3(-hx, 0f, 0f));  // left

                    indices.Add(baseIdx);     indices.Add(baseIdx + 1);
                    indices.Add(baseIdx + 1); indices.Add(baseIdx + 2);
                    indices.Add(baseIdx + 2); indices.Add(baseIdx + 3);
                    indices.Add(baseIdx + 3); indices.Add(baseIdx);
                }
            }

            var mesh = new Mesh();
            mesh.indexFormat = verts.Count > 65000
                ? UnityEngine.Rendering.IndexFormat.UInt32
                : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(verts);
            mesh.SetIndices(indices.ToArray(), MeshTopology.Lines, 0);

            overlayGo.AddComponent<MeshFilter>().mesh = mesh;
            var mr = overlayGo.AddComponent<MeshRenderer>();
            var mat = new Material(Shader.Find("Sprites/Default"));
            mat.color = new Color(0.8f, 0.8f, 0.8f, 0.5f);  // 시설물 편집 ui 의 grid 색
            mr.material = mat;
            mr.sortingLayerName = "Foreground";
            mr.sortingOrder = 9999;
        }

        public void Destroy()
        {
            if (overlayGo != null)
            {
                UnityEngine.Object.Destroy(overlayGo);
                overlayGo = null;
            }
            ClearHighlight();
            lastGrid = null;
        }

        public void HighlightCell(Vector3Int cell, Color color)
        {
            if (lastGrid == null)
            {
                return;
            }

            ClearHighlight();

            highlightGo = new GameObject("DebugGridHighlight");
            highlightGo.transform.SetParent(transform, false);

            float hx = lastGrid.cellSize.x * 0.5f;
            float hy = lastGrid.cellSize.y * 0.5f;
            Vector3 c = lastGrid.GetCellCenterWorld(cell);

            var mesh = new Mesh();
            mesh.SetVertices(new[]
            {
                c + new Vector3(0f, hy, 0f),
                c + new Vector3(hx, 0f, 0f),
                c + new Vector3(0f, -hy, 0f),
                c + new Vector3(-hx, 0f, 0f),
            });
            mesh.SetIndices(
                new[] { 0, 1, 2, 0, 2, 3 },
                MeshTopology.Triangles,
                0);

            highlightGo.AddComponent<MeshFilter>().mesh = mesh;
            var mr = highlightGo.AddComponent<MeshRenderer>();
            var mat = new Material(Shader.Find("Sprites/Default"));
            mat.color = color;
            mr.material = mat;
            mr.sortingLayerName = "Foreground";
            mr.sortingOrder = 9998;
        }

        public void ClearHighlight()
        {
            if (highlightGo != null)
            {
                UnityEngine.Object.Destroy(highlightGo);
                highlightGo = null;
            }
        }

        private void OnDisable()
        {
            Destroy();
        }
    }
}
