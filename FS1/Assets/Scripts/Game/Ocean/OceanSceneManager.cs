using System;
using System.Collections;
using FS1.Core.Config;
using FS1.Game.Ocean.Data;
using FS1.Game.Ocean.Rendering;
using UnityEngine;

namespace FS1.Game.Ocean
{
    [DefaultExecutionOrder(-100)]
    public sealed class OceanSceneManager : MonoBehaviour
    {
        [Header("Scene References")]
        [SerializeField]
        private ShipController shipController;

        [SerializeField]
        private OceanCamera oceanCamera;

        [SerializeField]
        private CopyTextureRenderer copyTextureRenderer;

        [SerializeField]
        private ShaderRenderer shaderRenderer;

        [SerializeField]
        private PortMarkerManager portMarkerManager;

        [SerializeField]
        private ShipRenderer shipRenderer;

        [Header("Resources")]
        [SerializeField]
        private string tilesetResourcePath = "OceanMap/worldTileset";

        [SerializeField]
        private string shipSpriteResourcePath = "OceanMap/worldShips";

        [SerializeField]
        private string portDatabaseResourcePath = "OceanMap/PortDatabase";

        private IOceanConfig config;
        private WorldTilemapData tilemapData;
        private OceanCollision collision;
        private PortDatabase portDb;

        private void Awake()
        {
            config = Resources.Load<GameConfig>("Config/GameConfig")
                ?? throw new InvalidOperationException(
                    "[OceanSceneManager] GameConfig not found at Resources/Config/GameConfig. " +
                    "Create a GameConfig ScriptableObject and place it in Assets/Resources/Config/GameConfig.asset");

            StartCoroutine(LoadAndInit());
        }

        private IEnumerator LoadAndInit()
        {
            var tilemapRequest = Resources.LoadAsync<TextAsset>("OceanMap/worldTilemap");
            yield return tilemapRequest;

            var windsRequest = Resources.LoadAsync<TextAsset>("OceanMap/windsCurrent");
            yield return windsRequest;

            var tilemapAsset = tilemapRequest.asset as TextAsset
                ?? throw new InvalidOperationException("worldTilemap.bytes not found in Resources/OceanMap/");

            var windsAsset = windsRequest.asset as TextAsset
                ?? throw new InvalidOperationException("windsCurrent.bytes not found in Resources/OceanMap/");

            var tileset = Resources.Load<Texture2D>(tilesetResourcePath)
                ?? throw new InvalidOperationException($"Tileset not found at Resources/{tilesetResourcePath}");

            var shipSprite = Resources.Load<Texture2D>(shipSpriteResourcePath)
                ?? throw new InvalidOperationException($"Ship sprite not found at Resources/{shipSpriteResourcePath}");

            portDb = Resources.Load<PortDatabase>(portDatabaseResourcePath);
            if (portDb == null)
            {
                Debug.LogWarning($"[OceanSceneManager] PortDatabase not found at Resources/{portDatabaseResourcePath}. Port markers will be empty.");
                portDb = ScriptableObject.CreateInstance<PortDatabase>();
            }

            // Fill inland water (disconnected from the ocean) with land bytes so
            // unreachable lakes render as land and A* never picks them as targets.
            byte[] cleanedBytes = OceanReachability.MarkInlandWaterAsLand(tilemapAsset.bytes);
            tilemapData = new WorldTilemapData(cleanedBytes);
            var windData = new WindCurrentData(windsAsset.bytes);
            collision = new OceanCollision(tilemapData);

            IShipSpeedStrategy speedStrategy = config.OceanSpeedMode == OceanSpeedMode.Fixed
                ? (IShipSpeedStrategy)new FixedSpeedStrategy(config)
                : new WindCurrentSystem(windData);

            // Debug/test start: just offshore of Lisbon so the port marker is visible.
            var startPos = new Vector2(835f, 358f);

            startPos = FindNearestSeaPosition(startPos);

            shipController.Init(startPos, collision, speedStrategy);
            oceanCamera.Init(shipController);
            oceanCamera.OnWorldTileClicked += HandleWorldClick;

            IWorldRenderer activeRenderer;
            if (config.OceanRendererMode == OceanRendererMode.Shader && shaderRenderer != null)
            {
                shaderRenderer.Init(tilemapData, tileset);
                if (copyTextureRenderer != null) copyTextureRenderer.gameObject.SetActive(false);
                activeRenderer = shaderRenderer;
            }
            else
            {
                copyTextureRenderer.Init(tilemapData, tileset);
                if (shaderRenderer != null) shaderRenderer.gameObject.SetActive(false);
                activeRenderer = copyTextureRenderer;
            }

            var driver = GetComponent<WorldTilemapRendererDriver>()
                      ?? gameObject.AddComponent<WorldTilemapRendererDriver>();
            driver.Init(activeRenderer, oceanCamera);

            portMarkerManager.Init(oceanCamera, portDb);
            shipRenderer.Init(shipController, oceanCamera, shipSprite);
        }

        private void HandleWorldClick(Vector2 worldPos)
        {
            Vector2 goal = worldPos;

            if (config.OceanOnlyCanMoveToPort)
            {
                if (portDb == null || portDb.ports.Count == 0) return;
                goal = FindNearestPortPosition(worldPos);
            }

            // Ports (and coast clicks) often land on land tiles — snap to adjacent sea.
            int gx = Mathf.RoundToInt(goal.x);
            int gy = Mathf.RoundToInt(goal.y);
            if (gy < 0 || gy >= WorldTilemapData.Rows || tilemapData.IsLand(gx, gy))
            {
                goal = FindNearestSeaPosition(goal);
            }

            var path = OceanPathfinder.FindPath(shipController.Position, goal, tilemapData);
            if (path != null)
            {
                shipController.SetPath(path);
                oceanCamera.ResetPan();
            }
            else
            {
                Debug.Log($"[OceanSceneManager] No path from {shipController.Position} to {goal}");
            }
        }

        private Vector2 FindNearestSeaPosition(Vector2 pos, int searchRadius = 15)
        {
            int x = Mathf.RoundToInt(pos.x);
            int y = Mathf.RoundToInt(pos.y);

            if (!tilemapData.IsLand(x, y)) return pos;

            for (int r = 1; r <= searchRadius; r++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                        int nx = ((x + dx) % WorldTilemapData.Columns + WorldTilemapData.Columns)
                               % WorldTilemapData.Columns;
                        int ny = y + dy;
                        if (ny < 0 || ny >= WorldTilemapData.Rows) continue;
                        if (!tilemapData.IsLand(nx, ny))
                            return new Vector2(nx, ny);
                    }
                }
            }

            Debug.LogWarning($"[OceanSceneManager] No sea tile found within {searchRadius} tiles of {pos}");
            return pos;
        }

        private Vector2 FindNearestPortPosition(Vector2 worldPos)
        {
            float bestDist = float.MaxValue;
            Vector2 best = worldPos;
            int halfCols = WorldTilemapData.Columns / 2;

            foreach (var port in portDb.ports)
            {
                float dx = worldPos.x - port.worldX;
                if (dx > halfCols) dx -= WorldTilemapData.Columns;
                else if (dx < -halfCols) dx += WorldTilemapData.Columns;
                float dy = worldPos.y - port.worldY;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = new Vector2(port.worldX, port.worldY);
                }
            }

            return best;
        }

        private void OnDestroy()
        {
            if (oceanCamera != null)
                oceanCamera.OnWorldTileClicked -= HandleWorldClick;
        }
    }
}
