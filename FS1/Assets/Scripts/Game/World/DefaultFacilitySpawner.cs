using System.Linq;
using UnityEngine;
using FS1.Cms;

namespace FS1.Game.World
{
    /// <summary>
    /// Spawns facilities defined in CmsDefaultFacilityTable at game start.
    /// Reads CMS data for position, sprite, and footprint size.
    /// </summary>
    public sealed class DefaultFacilitySpawner : MonoBehaviour
    {
        private const float PixelsPerUnit = 64f;
        private const string SpritePath = "Art/Facility/";

        private bool spawned;
        private Grid grid;

        /// <summary>
        /// Called by IslandTilemapBuilder after passability is set up.
        /// </summary>
        public void SpawnFromBuilder(Grid grid)
        {
            this.grid = grid;

            if (spawned)
            {
                return;
            }

            if (!CmsManager.IsInitialized)
            {
                CmsManager.Initialize();
                Debug.Log(
                    "[DefaultFacilitySpawner] CMS initialized (MainScene fallback).");
            }

            SpawnAll();
            spawned = true;
        }

        private void SpawnAll()
        {
            var rows = CmsManager.GetAllDefaultFacilityRows().ToList();

            foreach (CmsDefaultFacilityRow row in rows)
            {
                CmsFacilityRow facility = row.FacilityNoRow;
                if (facility == null)
                {
                    Debug.LogWarning(
                        $"DefaultFacility {row.No}: FacilityNo {row.FacilityNo} not found.");
                    continue;
                }

                SpawnFacility(row, facility);
            }

            Debug.Log($"[DefaultFacilitySpawner] Spawned {rows.Count} facilities.");
        }

        private void SpawnFacility(
            CmsDefaultFacilityRow defaultRow, CmsFacilityRow facility)
        {
            string path = SpritePath + facility.Sprite;
            Texture2D texture = Resources.Load<Texture2D>(path);

            if (texture == null)
            {
                Debug.LogWarning(
                    $"Sprite not found: {path}");
                return;
            }

            Sprite sprite = Sprite.Create(
                texture,
                new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0f),
                PixelsPerUnit);

            var go = new GameObject(
                $"Facility_{facility.Sprite}_{defaultRow.No}");
            go.transform.SetParent(transform, false);

            var cellPos = new Vector3Int(defaultRow.PosX, defaultRow.PosY, 0);
            Vector3 worldPos = grid.CellToWorld(cellPos);

            // Isometric: CellToWorld returns the bottom vertex of cell (PosX, PosY),
            // which is also the bottom vertex of the NxM footprint diamond. Sprite
            // pivot (0.5, 0) aligns there without offset.
            // Rectangle (TopDown): CellToWorld returns bottom-left of cell. Center the
            // sprite horizontally on the NxM footprint by offsetting by Width/2 cells.
            if (grid.cellLayout != GridLayout.CellLayout.Isometric)
            {
                worldPos.x += facility.Width * grid.cellSize.x * 0.5f;
            }
            go.transform.position = worldPos;

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingLayerName = "Objects";
            sr.sortingOrder = -(int)(go.transform.position.y * 100);

            // Block footprint tiles if facility is not passable.
            if (!facility.IsPassable && PassabilityManager.Instance != null)
            {
                for (int dx = 0; dx < facility.Width; dx++)
                {
                    for (int dy = 0; dy < facility.Height; dy++)
                    {
                        PassabilityManager.Instance.SetBlocked(
                            defaultRow.PosX + dx,
                            defaultRow.PosY + dy,
                            "facility");
                    }
                }
            }
        }
    }
}
