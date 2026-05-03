using System.Collections.Generic;
using UnityEngine;

namespace GameDebug
{
    /// <summary>
    /// QV-active grid overlay for the in-game console (`grid` command).
    /// Draws iso-diamond cell outlines using a runtime Mesh with
    /// MeshTopology.Lines so the overlay is visible in both Scene and
    /// Game view. Cell range is +/- radius around (0,0).
    /// </summary>
    public sealed class ConsoleCommandGridOverlay : MonoBehaviour
    {
        private GameObject overlayGo;

        public bool IsActive => overlayGo != null;

        public void Draw(UnityEngine.Grid grid, int radius, Vector3Int center = default)
        {
            if (grid == null)
            {
                return;
            }

            Destroy();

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
            mat.color = new Color(0f, 1f, 0f, 0.6f);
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
        }

        private void OnDisable()
        {
            Destroy();
        }
    }
}
