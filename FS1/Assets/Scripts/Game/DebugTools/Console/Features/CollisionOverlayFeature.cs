using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Features
{
    /// <summary>
    /// Owns the collision-overlay GameObject. Built on enable, destroyed on
    /// disable. Auto-resets on scene change because the overlay GO belongs to
    /// the unloaded scene (Unity destroys it; we just null the C# ref and
    /// clear the bool so the next toggle starts from a clean state).
    /// </summary>
    public sealed class CollisionOverlayFeature
        : ICollisionOverlayFeature, IConsoleSceneObserver
    {
        // Tile iteration range around (0,0) for collider scan. Covers the full
        // homestead tile range around origin; retune if map size changes.
        private const int IterRange = 150;

        private GameObject overlay;

        public bool IsEnabled => overlay != null;

        public void SetEnabled(bool enabled, Action<string> log)
        {
            if (enabled == IsEnabled)
            {
                // Toggle to the same state is a no-op. Logging would be noise.
                return;
            }
            if (enabled)
            {
                Build(log);
            }
            else
            {
                Destroy(log);
            }
        }

        public void OnActiveSceneChanged(string fromSceneName, string toSceneName)
        {
            // The overlay GO was rooted in the unloaded scene and is already
            // destroyed by Unity at this point. Null the C# ref so the next
            // SetEnabled(true) builds a fresh overlay instead of branching on
            // a fake-null ref.
            overlay = null;
        }

        private void Build(Action<string> log)
        {
            Tilemap qvTilemap = ConsoleCommandHelpers.GetQvColliderTilemap();
            Grid grid = ConsoleCommandHelpers.GetActiveGrid(qvTilemap);

            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            int blockedCount = 0;

            bool isIso = grid != null
                && grid.cellLayout == GridLayout.CellLayout.Isometric;
            float hx = grid != null ? grid.cellSize.x * 0.5f : 0.5f;
            float hy = grid != null ? grid.cellSize.y * 0.5f : 0.5f;

            for (int x = -IterRange; x < IterRange; x++)
            {
                for (int y = -IterRange; y < IterRange; y++)
                {
                    if (!ConsoleCommandHelpers.IsBlockedAt(x, y, qvTilemap))
                    {
                        continue;
                    }

                    int baseIndex = vertices.Count;
                    if (isIso && grid != null)
                    {
                        Vector3 c = grid.GetCellCenterWorld(new Vector3Int(x, y, 0));
                        vertices.Add(c + new Vector3(0f, hy, 0f));   // top
                        vertices.Add(c + new Vector3(hx, 0f, 0f));   // right
                        vertices.Add(c + new Vector3(0f, -hy, 0f));  // bottom
                        vertices.Add(c + new Vector3(-hx, 0f, 0f));  // left
                    }
                    else
                    {
                        vertices.Add(new Vector3(x, y, 0f));
                        vertices.Add(new Vector3(x + 1f, y, 0f));
                        vertices.Add(new Vector3(x + 1f, y + 1f, 0f));
                        vertices.Add(new Vector3(x, y + 1f, 0f));
                    }
                    triangles.Add(baseIndex);
                    triangles.Add(baseIndex + 1);
                    triangles.Add(baseIndex + 2);
                    triangles.Add(baseIndex);
                    triangles.Add(baseIndex + 2);
                    triangles.Add(baseIndex + 3);
                    blockedCount++;
                }
            }

            overlay = new GameObject("DebugCollisionOverlay");
            var mesh = new Mesh();
            mesh.indexFormat = vertices.Count > 65000
                ? UnityEngine.Rendering.IndexFormat.UInt32
                : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.vertices = vertices.ToArray();
            mesh.triangles = triangles.ToArray();
            mesh.RecalculateNormals();

            overlay.AddComponent<MeshFilter>().mesh = mesh;
            var mr = overlay.AddComponent<MeshRenderer>();
            var mat = new Material(Shader.Find("Sprites/Default"));
            mat.color = new Color(1f, 0f, 0f, 0.35f);
            mr.material = mat;
            mr.sortingLayerName = isIso ? "Foreground" : "Objects";
            mr.sortingOrder = 9998;

            log?.Invoke($"Collision overlay ON ({blockedCount} blocked tiles)");
        }

        private void Destroy(Action<string> log)
        {
            if (overlay != null)
            {
                UnityEngine.Object.Destroy(overlay);
            }
            overlay = null;
            log?.Invoke("Collision overlay OFF");
        }
    }
}
#endif
