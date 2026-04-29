using UnityEngine;

namespace FS1.Game.World
{
    public sealed class FacilityEditTileOverlay : MonoBehaviour
    {
        private const string GreenTexturePath = "Art/FacilityEdit/GreenBox32";
        private const string RedTexturePath = "Art/FacilityEdit/RedBox32";
        private const float TileAlpha = 0.6f;

        private GameObject[] tileObjects;
        private Sprite greenSprite;
        private Sprite redSprite;
        private int baseSortingOrder;

        private void Awake()
        {
            var greenTexture = Resources.Load<Texture2D>(GreenTexturePath);
            var redTexture = Resources.Load<Texture2D>(RedTexturePath);

            if (greenTexture == null)
            {
                Debug.LogError("[FacilityEditTileOverlay] GreenBox32 not found at " + GreenTexturePath);
            }
            else
            {
                greenSprite = CreateSprite(greenTexture);
            }

            if (redTexture == null)
            {
                Debug.LogError("[FacilityEditTileOverlay] RedBox32 not found at " + RedTexturePath);
            }
            else
            {
                redSprite = CreateSprite(redTexture);
            }
        }

        public void Show(int posX, int posY, int width, int height, Grid grid, int facilityBaseSortingOrder)
        {
            baseSortingOrder = facilityBaseSortingOrder;
            Hide();
            tileObjects = new GameObject[width * height];

            bool anyBlocked = IsAnyTileBlocked(posX, posY, width, height);
            for (int dx = 0; dx < width; dx++)
            {
                for (int dy = 0; dy < height; dy++)
                {
                    int index = dx * height + dy;
                    tileObjects[index] = CreateTileObject(posX + dx, posY + dy, grid, anyBlocked);
                }
            }
        }

        public void UpdatePosition(int posX, int posY, int width, int height, Grid grid)
        {
            if (tileObjects == null || tileObjects.Length != width * height)
            {
                Show(posX, posY, width, height, grid, baseSortingOrder);
                return;
            }

            bool anyBlocked = IsAnyTileBlocked(posX, posY, width, height);
            for (int dx = 0; dx < width; dx++)
            {
                for (int dy = 0; dy < height; dy++)
                {
                    int index = dx * height + dy;
                    UpdateTileObject(tileObjects[index], posX + dx, posY + dy, grid, anyBlocked);
                }
            }
        }

        private static bool IsAnyTileBlocked(int posX, int posY, int width, int height)
        {
            if (PassabilityManager.Instance == null)
            {
                return false;
            }
            for (int dx = 0; dx < width; dx++)
            {
                for (int dy = 0; dy < height; dy++)
                {
                    if (PassabilityManager.Instance.IsBlocked(posX + dx, posY + dy))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        public void Hide()
        {
            if (tileObjects == null)
            {
                return;
            }

            foreach (GameObject tile in tileObjects)
            {
                if (tile != null)
                {
                    Destroy(tile);
                }
            }

            tileObjects = null;
        }

        private GameObject CreateTileObject(int tileX, int tileY, Grid grid, bool anyBlocked)
        {
            Sprite sprite = anyBlocked ? redSprite : greenSprite;
            if (sprite == null)
            {
                return new GameObject($"TileOverlay_{tileX}_{tileY}");
            }

            Vector3 worldPos = TileWorldCenter(tileX, tileY, grid);

            var go = new GameObject($"TileOverlay_{tileX}_{tileY}");
            go.transform.SetParent(transform, false);
            go.transform.position = worldPos;

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.color = new Color(1f, 1f, 1f, TileAlpha);
            sr.sortingLayerName = "Objects";
            sr.sortingOrder = baseSortingOrder - 1;

            return go;
        }

        private void UpdateTileObject(GameObject tileObject, int tileX, int tileY, Grid grid, bool anyBlocked)
        {
            if (tileObject == null)
            {
                return;
            }

            tileObject.transform.position = TileWorldCenter(tileX, tileY, grid);

            var sr = tileObject.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                sr.sprite = anyBlocked ? redSprite : greenSprite;
            }
        }

        private static Vector3 TileWorldCenter(int tileX, int tileY, Grid grid)
        {
            Vector3 pos = grid.CellToWorld(new Vector3Int(tileX, tileY, 0));
            pos.x += grid.cellSize.x * 0.5f;
            pos.y += grid.cellSize.y * 0.5f;
            return pos;
        }

        private static Sprite CreateSprite(Texture2D texture)
        {
            return Sprite.Create(
                texture,
                new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f),
                texture.width);
        }

        private void OnDestroy()
        {
            Hide();
            if (greenSprite != null)
            {
                Destroy(greenSprite);
            }
            if (redSprite != null)
            {
                Destroy(redSprite);
            }
        }
    }
}
