using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Core.Assets;
using FS1.Core.Config;
using FS1.Game.Ocean.Data;
using FS1.Game.Ocean.Rendering;
using UnityEngine;
using VContainer;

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
        private ShaderRenderer shaderRenderer;

        [SerializeField]
        private PortMarkerManager portMarkerManager;

        [SerializeField]
        private ShipRenderer shipRenderer;

        private const string GameConfigAddress = "GameConfig";
        private const string WorldTilemapAddress = "worldTilemap";
        private const string WindsCurrentAddress = "windsCurrent";
        private const string WorldTilesetAddress = "worldTileset";
        private const string WorldShipsAddress = "worldShips";
        private const string PortDatabaseAddress = "PortDatabase";
        private const string PortsCsvAddress = "Ports";

        // Default A* snap radius used when a port has no override in Ports.csv.
        private const int DefaultPortSnapRadius = 20;

        // Debug-only. Do not consume from production code.
        public WorldTilemapData TilemapData => tilemapData;
        public IReadOnlyList<PortEntry> Ports => portDb?.ports;

        private IAssetLoader assetLoader;
        private IOceanConfig config;
        private WorldTilemapData tilemapData;
        private OceanCollision collision;
        private PortDatabase portDb;
        private PortEntry? pendingPort;
        private bool[] reachableNavigableMask;
        private readonly Dictionary<string, int> portSnapRadiusByName
            = new Dictionary<string, int>();

        [Inject]
        public void Construct(IAssetLoader assetLoader)
        {
            this.assetLoader = assetLoader;
        }

        private async UniTaskVoid Start()
        {
            CancellationToken ct = this.GetCancellationTokenOnDestroy();
            try
            {
                var (cfg, tilemapAsset, windsAsset, tileset, shipSprite, dbAsset, portsCsv) =
                    await UniTask.WhenAll(
                        assetLoader.LoadCachedAsync<GameConfig>(GameConfigAddress, ct),
                        assetLoader.LoadCachedAsync<TextAsset>(WorldTilemapAddress, ct),
                        assetLoader.LoadCachedAsync<TextAsset>(WindsCurrentAddress, ct),
                        assetLoader.LoadCachedAsync<Texture2D>(WorldTilesetAddress, ct),
                        assetLoader.LoadCachedAsync<Texture2D>(WorldShipsAddress, ct),
                        assetLoader.LoadCachedAsync<PortDatabase>(PortDatabaseAddress, ct),
                        assetLoader.LoadCachedAsync<TextAsset>(PortsCsvAddress, ct));

                config = cfg ?? throw new InvalidOperationException(
                    "[OceanSceneManager] GameConfig not found at Addressables address 'GameConfig'.");
                if (tilemapAsset == null)
                {
                    throw new InvalidOperationException("worldTilemap not found at Addressables address 'worldTilemap'.");
                }
                if (windsAsset == null)
                {
                    throw new InvalidOperationException("windsCurrent not found at Addressables address 'windsCurrent'.");
                }
                if (tileset == null)
                {
                    throw new InvalidOperationException("Tileset not found at Addressables address 'worldTileset'.");
                }
                if (shipSprite == null)
                {
                    throw new InvalidOperationException("Ship sprite not found at Addressables address 'worldShips'.");
                }

                if (dbAsset == null)
                {
                    Debug.LogWarning("[OceanSceneManager] PortDatabase not found at Addressables address 'PortDatabase'. Port markers will be empty.");
                    portDb = ScriptableObject.CreateInstance<PortDatabase>();
                }
                else
                {
                    portDb = dbAsset;
                }

                LoadPortOverrides(portsCsv);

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

                // Flood-fill the ship's 2x2 connectivity component once so per-port snaps
                // reject isolated river pockets (e.g. Seville's Guadalquivir narrows) and
                // only pick goal tiles A* can actually reach.
                reachableNavigableMask = OceanPathfinder.ComputeReachableNavigableMask(startPos, tilemapData);

                shipController.Init(startPos, collision, speedStrategy);
                oceanCamera.Init(shipController, config.MinZoom, config.MaxZoom);
                oceanCamera.OnWorldTileClicked += HandleWorldClick;

                shaderRenderer.Init(tilemapData, tileset);
                IWorldRenderer activeRenderer = shaderRenderer;

                var driver = GetComponent<WorldTilemapRendererDriver>()
                          ?? gameObject.AddComponent<WorldTilemapRendererDriver>();
                driver.Init(activeRenderer, oceanCamera);

                portMarkerManager.Init(oceanCamera, portDb);
                portMarkerManager.PortClicked += HandlePortClicked;
                shipRenderer.Init(shipController, oceanCamera, shipSprite);
                shipController.PathCompleted += HandleShipArrived;
            }
            catch (OperationCanceledException)
            {
            }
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

            var path = OceanPathfinder.FindPath(
                shipController.Position, goal, tilemapData,
                reachableMask: reachableNavigableMask);
            if (path != null)
            {
                pendingPort = null;
                shipController.SetPath(path);
                oceanCamera.ResetPan();
            }
            else
            {
                Debug.Log($"[OceanSceneManager] No path from {shipController.Position} to {goal}");
            }
        }

        private void HandlePortClicked(PortEntry port)
        {
            // Pass the port's raw tile straight to the pathfinder; it will snap to the
            // nearest 2x2-navigable tile within `snapRadius`. Per-port overrides in
            // Ports.csv let inland ports (e.g. Seville in the Guadalquivir) use a larger
            // radius so the snap reaches open sea.
            int snapRadius = portSnapRadiusByName.TryGetValue(port.name, out int r)
                ? r
                : DefaultPortSnapRadius;

            Vector2 portPos = new Vector2(port.worldX, port.worldY);
            var path = OceanPathfinder.FindPath(
                shipController.Position, portPos, tilemapData,
                snapRadius: snapRadius,
                reachableMask: reachableNavigableMask);

            if (path != null)
            {
                pendingPort = port;
                shipController.SetPath(path);
                oceanCamera.ResetPan();
                Debug.Log($"[OceanSceneManager] Heading to port '{port.name}' at ({port.worldX}, {port.worldY}). snapRadius={snapRadius}");
            }
            else
            {
                pendingPort = null;
                Debug.LogWarning($"[OceanSceneManager] No path to port '{port.name}' at ({port.worldX}, {port.worldY}) with snapRadius={snapRadius}");
            }
        }

        private void HandleShipArrived()
        {
            if (!pendingPort.HasValue) return;
            var p = pendingPort.Value;
            pendingPort = null;
            Debug.Log($"[OceanSceneManager] Arrived at sea tile {shipController.Position}. Attempting port entry: '{p.name}' ({p.worldX}, {p.worldY}).");
        }

        /// <summary>
        /// Parses Ports.csv into a name→snapRadius dictionary. CSV columns:
        /// name, worldX, worldY, snapRadius (last column optional per row).
        /// Rows with empty snapRadius keep the default (DefaultPortSnapRadius).
        /// </summary>
        private void LoadPortOverrides(TextAsset csv)
        {
            portSnapRadiusByName.Clear();
            if (csv == null)
            {
                Debug.LogWarning("[OceanSceneManager] Ports.csv not found at Addressables address 'Ports'. Using default snapRadius for all ports.");
                return;
            }

            var lines = csv.text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 1; i < lines.Length; i++) // skip header
            {
                var parts = lines[i].Split(',');
                if (parts.Length < 4) continue;
                string name = parts[0].Trim();
                string radiusStr = parts[3].Trim();
                if (name.Length == 0 || radiusStr.Length == 0) continue;
                if (int.TryParse(radiusStr, out int radius) && radius > 0)
                {
                    portSnapRadiusByName[name] = radius;
                }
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
            if (portMarkerManager != null)
                portMarkerManager.PortClicked -= HandlePortClicked;
            if (shipController != null)
                shipController.PathCompleted -= HandleShipArrived;
        }
    }
}
