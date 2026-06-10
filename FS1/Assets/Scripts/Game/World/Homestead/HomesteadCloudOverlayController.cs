using UnityEngine;
using UnityEngine.Tilemaps;
using VContainer;
#if UNITY_EDITOR
using FS1.Core.Config;
using UnityEngine.Serialization;
#endif

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Scene Binder — manages cloud tiles on the CloudOverlay Tilemap. The CloudOverlay sorting
    /// layer sits BELOW GameplayYSort (a documented Y-sort exception), so the opaque cloud renders
    /// behind facilities/player while still covering unexplored ground.
    ///
    /// Static zones (outside MaxBounds + sea beyond near-sea reveal) are pre-baked
    /// into the scene via FS1/Bake All and never touched at runtime.
    ///
    /// Dynamic zone (MaxBounds 100x100): filled with cloud in Start() after server
    /// data is available, then CurrentBounds is cleared. Expands clear additional
    /// tiles via BoundsChanged.
    ///
    /// Sea X mask: sea rows (y &lt; ownedBounds.yMin) outside the homestead's horizontal
    /// cloud boundary are also clouded at runtime so they match the land cloud edge.
    /// ApplySeaXCloudMask handles this for Start, OnBoundsChanged, and BakeStaticClouds.
    /// </summary>
    public sealed class HomesteadCloudOverlayController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Tilemap cloudTilemap;
        [SerializeField] private TileBase cloudTile;
        [SerializeField] private HomesteadCloudOverlayProfile profile;

#if UNITY_EDITOR
        // Editor-only bake. Inspector 슬롯은 concrete HomesteadConfig 로 유지 (Unity 가
        // interface 를 직렬화하지 못함). 본문에서는 IHomesteadMapConfig 한 줄 접근자만 사용 —
        // 다른 서브시스템 필드가 새 나오지 않도록 (GameConfig.cs 상단 주석의 규칙).
        // [FormerlySerializedAs("gameConfigAsset")]: 직렬화 키 매핑 — 단, 타입이
        // GameConfig → HomesteadConfig 로 바뀌었으므로 기존 씬의 참조는 복원되지 않는다.
        // HomesteadScene 에서 HomesteadConfig.asset 을 다시 연결해야 베이크가 동작한다.
        [Header("Editor Bake")]
        [FormerlySerializedAs("gameConfigAsset")]
        [SerializeField] private HomesteadConfig homesteadConfigAsset;
        private IHomesteadMapConfig MapConfig => homesteadConfigAsset;
#endif

        private IOwnedAreaService ownedAreaService;

        private void Start()
        {
            if (ownedAreaService == null || cloudTilemap == null || cloudTile == null)
            {
                Debug.LogError($"[HomesteadCloudOverlayController] Missing reference on {gameObject.name}. Check Inspector.", this);
                return;
            }

            BoundsInt maxBounds = ownedAreaService.MaxBounds;
            BoundsInt currentBounds = ownedAreaService.CurrentBounds;
            FillBounds(maxBounds);
            ClearOwnedArea(ClampTo(ExpandLandSides(currentBounds, 1), maxBounds));
            ApplySeaXCloudMask(currentBounds, ownedAreaService.MapBounds);
        }

        private void OnDestroy()
        {
            if (ownedAreaService != null)
            {
                ownedAreaService.BoundsChanged -= OnBoundsChanged;
            }
        }

        [Inject]
        public void Construct(IOwnedAreaService ownedAreaService)
        {
            this.ownedAreaService = ownedAreaService;
            ownedAreaService.BoundsChanged += OnBoundsChanged;
        }

        /// <summary>
        /// True if a cloud tile currently covers the cell containing <paramref name="worldPos"/>.
        /// The ship-arrival animator uses this to keep the moving ship below the cloud (hidden)
        /// over clouded sea and above the dock over cleared water. Null-safe: a missing cloud
        /// tilemap returns false (treated as cleared → ship draws above the dock).
        /// </summary>
        public bool IsWorldPositionClouded(Vector3 worldPos)
        {
            if (cloudTilemap == null)
            {
                return false;
            }
            return cloudTilemap.HasTile(cloudTilemap.WorldToCell(worldPos));
        }

#if UNITY_EDITOR
        // Called by FS1/Bake All editor menu.
        // Bakes static cloud tiles (outside MaxBounds + sea beyond near-sea reveal).
        // The dynamic zone (MaxBounds) is handled at runtime in Start().
        public void BakeStaticClouds()
        {
            if (cloudTilemap == null || cloudTile == null || profile == null
                || homesteadConfigAsset == null)
            {
                Debug.LogError(
                    "[HomesteadCloudOverlayController] Assign cloudTilemap, cloudTile, profile, "
                    + "and homesteadConfigAsset before baking.", this);
                return;
            }

            int mapSize = MapConfig.MapSideLengthInTiles;
            const int maxOwnedSide = 100;
            const int initialSide = FS1.Cms.HomesteadInitialOwnedAreaSideLengthInTiles.Value;
            int baseOrigin = (mapSize - maxOwnedSide) / 2;
            int initX = baseOrigin + (maxOwnedSide - initialSide) / 2;
            int initY = baseOrigin;

            var mapBounds = new BoundsInt(0, 0, 0, mapSize, mapSize, 1);
            var maxBounds = new BoundsInt(baseOrigin, baseOrigin, 0, maxOwnedSide, maxOwnedSide, 1);
            var initialOwned = new BoundsInt(initX, initY, 0, initialSide, initialSide, 1);

            cloudTilemap.ClearAllTiles();
            FillOutsideMaxBounds(mapBounds, maxBounds);
            ClearNearSea(mapBounds, initialOwned, profile.SeaRevealStartOffset, profile.SeaStepDepth);
            ApplySeaXCloudMask(initialOwned, mapBounds);

            UnityEditor.EditorUtility.SetDirty(cloudTilemap);
            Debug.Log("[HomesteadCloudOverlayController] Static cloud bake complete.");
        }
#endif

        private void OnBoundsChanged(BoundsInt newOwnedBounds)
        {
            if (cloudTilemap == null)
            {
                return;
            }
            ClearOwnedArea(ClampTo(ExpandLandSides(newOwnedBounds, 1), ownedAreaService.MaxBounds));
            ApplySeaXCloudMask(newOwnedBounds, ownedAreaService.MapBounds);
        }

        private void FillBounds(BoundsInt bounds)
        {
            foreach (Vector3Int pos in bounds.allPositionsWithin)
            {
                cloudTilemap.SetTile(pos, cloudTile);
            }
        }

        private void ClearOwnedArea(BoundsInt ownedBounds)
        {
            foreach (Vector3Int pos in ownedBounds.allPositionsWithin)
            {
                cloudTilemap.SetTile(pos, null);
            }
        }

        // Expands left, right, and top only — sea is below yMin and handled by static bake.
        private static BoundsInt ExpandLandSides(BoundsInt bounds, int amount)
        {
            return new BoundsInt(
                bounds.xMin - amount,
                bounds.yMin,
                bounds.zMin,
                bounds.size.x + amount * 2,
                bounds.size.y + amount,
                bounds.size.z);
        }

        // Clamps bounds to the given limit so we never clear into static-cloud territory beyond MaxBounds.
        private static BoundsInt ClampTo(BoundsInt bounds, BoundsInt limit)
        {
            int xMin = Mathf.Max(bounds.xMin, limit.xMin);
            int yMin = Mathf.Max(bounds.yMin, limit.yMin);
            int xMax = Mathf.Min(bounds.xMax, limit.xMax);
            int yMax = Mathf.Min(bounds.yMax, limit.yMax);
            return new BoundsInt(xMin, yMin, bounds.zMin, Mathf.Max(0, xMax - xMin), Mathf.Max(0, yMax - yMin), bounds.size.z);
        }

        // Ensures sea rows (y < ownedBounds.yMin) outside the homestead's horizontal cloud boundary
        // are covered with cloud, matching the land cloud edge (ExpandLandSides+1: x < xMin-1, x >= xMax+1).
        // Scans outward from the boundary; breaks on an existing cloud tile since clouds are always contiguous.
        // Outer loop exits early when both sides are already fully cloud (staircase has narrowed past boundary).
        private void ApplySeaXCloudMask(BoundsInt ownedBounds, BoundsInt mapBounds)
        {
            int seaCloudLeft = ownedBounds.xMin - 2;
            int seaCloudRight = ownedBounds.xMax + 1;
            int coastY = ownedBounds.yMin;

            for (int y = coastY - 1; y >= mapBounds.yMin; y--)
            {
                bool leftAllCloud = true;
                for (int x = seaCloudLeft; x >= mapBounds.xMin; x--)
                {
                    if (cloudTilemap.GetTile(new Vector3Int(x, y, 0)) == cloudTile)
                    {
                        break;
                    }
                    cloudTilemap.SetTile(new Vector3Int(x, y, 0), cloudTile);
                    leftAllCloud = false;
                }

                bool rightAllCloud = true;
                for (int x = seaCloudRight; x < mapBounds.xMax; x++)
                {
                    if (cloudTilemap.GetTile(new Vector3Int(x, y, 0)) == cloudTile)
                    {
                        break;
                    }
                    cloudTilemap.SetTile(new Vector3Int(x, y, 0), cloudTile);
                    rightAllCloud = false;
                }

                if (leftAllCloud && rightAllCloud)
                {
                    break;
                }
            }
        }

#if UNITY_EDITOR
        private void FillOutsideMaxBounds(BoundsInt mapBounds, BoundsInt maxBounds)
        {
            for (int y = mapBounds.yMin; y < mapBounds.yMax; y++)
            {
                for (int x = mapBounds.xMin; x < mapBounds.xMax; x++)
                {
                    if (x >= maxBounds.xMin && x < maxBounds.xMax &&
                        y >= maxBounds.yMin && y < maxBounds.yMax)
                    {
                        continue;
                    }

                    cloudTilemap.SetTile(new Vector3Int(x, y, 0), cloudTile);
                }
            }
        }

        // Clears cloud from a symmetric staircase-shaped strip of sea below the initial owned area.
        // seaRevealStartOffset: tiles in from each edge before sea becomes visible (xMin+offset to xMax-offset at surface).
        // seaStepDepth: Y rows per staircase step; each step narrows the strip by 1 tile on each side.
        private void ClearNearSea(BoundsInt mapBounds, BoundsInt ownedBounds, int seaRevealStartOffset, int seaStepDepth)
        {
            int coastY = ownedBounds.yMin;

            for (int y = coastY - 1; y >= mapBounds.yMin; y--)
            {
                int depth = coastY - y;
                int steps = (depth - 1) / seaStepDepth;

                int leftBound = ownedBounds.xMin + seaRevealStartOffset + steps;
                int rightBound = ownedBounds.xMax - seaRevealStartOffset - steps;

                if (leftBound >= rightBound) break;

                for (int x = leftBound; x < rightBound; x++)
                {
                    cloudTilemap.SetTile(new Vector3Int(x, y, 0), null);
                }
            }
        }
#endif
    }
}
