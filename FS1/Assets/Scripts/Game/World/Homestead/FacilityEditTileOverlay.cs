using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using VContainer;
using FS1.Core.Assets;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    public sealed class FacilityEditTileOverlay : MonoBehaviour
    {
        private const string GreenAddress = "GreenIsoBox";
        private const string RedAddress = "RedIsoBox";
        private const float TileAlpha = 0.6f;

        private GameObject[] tileObjects;
        private Sprite greenSprite;
        private Sprite redSprite;
        private int baseSortingOrder;

        private PassabilityManager passability;
        private IAssetLoader assetLoader;

        [Inject]
        public void Construct(PassabilityManager passability, IAssetLoader assetLoader)
        {
            this.passability = passability;
            this.assetLoader = assetLoader;
        }

        private async UniTaskVoid Start()
        {
            CancellationToken ct = this.GetCancellationTokenOnDestroy();
            Texture2D greenTexture;
            Texture2D redTexture;
            try
            {
                greenTexture = await assetLoader.LoadCachedAsync<Texture2D>(GreenAddress, ct);
                redTexture = await assetLoader.LoadCachedAsync<Texture2D>(RedAddress, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (greenTexture != null)
            {
                greenSprite = CreateSprite(greenTexture);
            }
            if (redTexture != null)
            {
                redSprite = CreateSprite(redTexture);
            }
        }

        public void Show(int posX, int posY, int width, int height, Grid grid, int facilityBaseSortingOrder)
        {
            baseSortingOrder = facilityBaseSortingOrder;
            Hide();
            tileObjects = new GameObject[width * height];

            // Whole-footprint verdict: a single blocked cell paints EVERY tile red, so the
            // player reads "this placement is invalid" at a glance rather than hunting for the
            // one offending tile. All-green means the whole footprint is placeable.
            bool anyBlocked = IsAnyCellBlocked(posX, posY, width, height);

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

            // Re-evaluate the whole footprint each move; one blocked cell reddens every tile.
            bool anyBlocked = IsAnyCellBlocked(posX, posY, width, height);

            for (int dx = 0; dx < width; dx++)
            {
                for (int dy = 0; dy < height; dy++)
                {
                    int index = dx * height + dy;
                    UpdateTileObject(tileObjects[index], posX + dx, posY + dy, grid, anyBlocked);
                }
            }
        }

        // True when at least one cell in the width×height footprint anchored at (posX, posY)
        // is non-passable. Mirrors FacilityEditController.HasBlockedFootprintCell so the
        // overlay color and the OK-button validation always agree.
        private bool IsAnyCellBlocked(int posX, int posY, int width, int height)
        {
            if (passability == null)
            {
                return false;
            }
            for (int dx = 0; dx < width; dx++)
            {
                for (int dy = 0; dy < height; dy++)
                {
                    if (!passability.IsPassable(new Vector3Int(posX + dx, posY + dy, 0)))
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
            // Behind everything in GameplayYSort — sits on the ground under the facility.
            sr.sortingLayerName = SortingLayerUtil.Ground;
            sr.sortingOrder = baseSortingOrder + 1;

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
            return grid.GetCellCenterWorld(new Vector3Int(tileX, tileY, 0));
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
