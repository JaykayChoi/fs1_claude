using UnityEngine;
using UnityEngine.Tilemaps;
using VContainer;
#if UNITY_EDITOR
using FS1.Core.Config;
using UnityEngine.Serialization;
#endif

using FS1.Game.World.Coords;
using FS1.Models.Application;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Scene Binder — manages cloud tiles on the CloudOverlay Tilemap. The CloudOverlay sorting
    /// layer sits BELOW GameplayYSort (a documented Y-sort exception), so the opaque cloud renders
    /// behind facilities/player while still covering unexplored ground.
    ///
    /// Static far zone (outside MaxBounds, minus the sea band handled below) is pre-baked into the
    /// scene via FS1/Bake All and never touched at runtime.
    ///
    /// Dynamic region (repainted at runtime by RebuildClouds): the MaxBounds 100x100 land zone plus
    /// the near-sea band. Both Start() and OnBoundsChanged() call RebuildClouds, so an in-session
    /// territory expansion yields exactly the same picture as a relog (which reloads the baked scene
    /// and repaints once for the final bounds). The repaint is a full rebuild — the incremental
    /// mirror of HomesteadFenceBinder's ClearAll/ApplyAll — so it stays idempotent.
    ///
    /// Near-sea reveal: the baked staircase (ClearNearSea) reveals sea WIDE — SeaRevealStartOffset
    /// extends it well beyond the owned edges — and ApplySeaXCloudMask clips that wide reveal back to
    /// the current owned width. The mask only ADDS cloud, so widening the area needs the previous,
    /// narrower clip re-revealed first; RebuildClouds runs ClearNearSea before the mask on every
    /// update so the visible sea can both grow and shrink with the owned area.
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
        // Read-only friend-visit state (project-scoped). While visiting a friend's homestead the fog
        // is rendered fully-cleared — see RebuildClouds.
        private IReadOnlyFriendVisitState friendVisitState;

        private void Start()
        {
            if (ownedAreaService == null || cloudTilemap == null || cloudTile == null)
            {
                Debug.LogError($"[HomesteadCloudOverlayController] Missing reference on {gameObject.name}. Check Inspector.", this);
                return;
            }

            RebuildClouds();
        }

        private void OnDestroy()
        {
            if (ownedAreaService != null)
            {
                ownedAreaService.BoundsChanged -= OnBoundsChanged;
            }
        }

        [Inject]
        public void Construct(
            IOwnedAreaService ownedAreaService, IReadOnlyFriendVisitState friendVisitState)
        {
            this.ownedAreaService = ownedAreaService;
            this.friendVisitState = friendVisitState;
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
            int baseOrigin = (mapSize - maxOwnedSide) / 2;

            var mapBounds = new BoundsInt(0, 0, 0, mapSize, mapSize, 1);
            var maxBounds = new BoundsInt(baseOrigin, baseOrigin, 0, maxOwnedSide, maxOwnedSide, 1);
            var initialOwned = InitialOwnedBounds(maxBounds);

            cloudTilemap.ClearAllTiles();
            FillOutsideMaxBounds(mapBounds, maxBounds);
            ClearNearSea(mapBounds, initialOwned, profile.SeaRevealStartOffset, profile.SeaStepDepth);
            ApplySeaXCloudMask(initialOwned, mapBounds);

            UnityEditor.EditorUtility.SetDirty(cloudTilemap);
            Debug.Log("[HomesteadCloudOverlayController] Static cloud bake complete.");
        }
#endif

        // newOwnedBounds equals ownedAreaService.CurrentBounds here (Recompute sets the field, then
        // fires with it). RebuildClouds re-reads CurrentBounds so Start and this handler share one path.
        private void OnBoundsChanged(BoundsInt newOwnedBounds)
        {
            if (cloudTilemap == null)
            {
                return;
            }
            RebuildClouds();
        }

        // Idempotent full repaint of the runtime-managed cloud region: the MaxBounds land zone plus
        // the near-sea band. Called by both Start and OnBoundsChanged so a live expansion matches a
        // relog exactly (see class header). ClearNearSea re-reveals the full baked staircase before
        // ApplySeaXCloudMask re-clips it — the add-only mask cannot widen the visible sea on its own.
        private void RebuildClouds()
        {
            // VISITOR READ-ONLY: a friend's homestead is shown fully explored (no fog). The cloud
            // overlay normally renders the VISITOR's own explored state, which would both leak the
            // visitor's own progress and hide the friend's map — so while visiting, clear every cloud
            // tile and render nothing fogged. This controller registers no readiness token, so the
            // early clear is gate-safe. The own homestead rebuild after go-home restores real fog.
            if (friendVisitState != null && friendVisitState.IsVisiting)
            {
                cloudTilemap.ClearAllTiles();
                return;
            }

            BoundsInt maxBounds = ownedAreaService.MaxBounds;
            BoundsInt currentBounds = ownedAreaService.CurrentBounds;
            BoundsInt mapBounds = ownedAreaService.MapBounds;

            FillBounds(maxBounds);
            ClearOwnedArea(ClampTo(ExpandLandSides(currentBounds, 1), maxBounds));

            if (profile != null)
            {
                ClearNearSea(mapBounds, InitialOwnedBounds(maxBounds), profile.SeaRevealStartOffset, profile.SeaStepDepth);
            }
            ApplySeaXCloudMask(currentBounds, mapBounds);
        }

        // Initial (pre-expansion) owned bounds — the anchor the near-sea staircase is measured from,
        // matching the values BakeStaticClouds bakes with. baseOrigin is MaxBounds' origin and the
        // max owned side is MaxBounds' size; the initial area is centred horizontally, bottom-aligned.
        private static BoundsInt InitialOwnedBounds(BoundsInt maxBounds)
        {
            int maxOwnedSide = maxBounds.size.x;
            int initialSide = FS1.Cms.HomesteadInitialOwnedAreaSideLengthInTiles.Value;
            int initX = maxBounds.xMin + (maxOwnedSide - initialSide) / 2;
            int initY = maxBounds.yMin;
            return new BoundsInt(initX, initY, 0, initialSide, initialSide, 1);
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

        // Clears cloud from a symmetric staircase-shaped strip of sea below the initial owned area.
        // Runs at runtime (via RebuildClouds) as well as during the bake: re-revealing the full baked
        // staircase each update is what lets ApplySeaXCloudMask re-clip the sea to the current owned
        // width — the mask only adds cloud, so the reveal must be restored before it can widen again.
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
#endif
    }
}
