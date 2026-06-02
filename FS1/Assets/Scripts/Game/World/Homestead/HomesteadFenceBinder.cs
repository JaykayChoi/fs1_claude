using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using VContainer;
using FS1.Core.Assets;
using FS1.Models.Application;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    public sealed class HomesteadFenceBinder : MonoBehaviour
    {
        [SerializeField] private string sideFenceSpriteName = "BoundaryFence_1";
        [SerializeField] private string topFenceSpriteName = "BoundaryFence_1";
        [SerializeField] private string cornerLeftSpriteName = "BoundaryFence_5";
        [SerializeField] private string cornerRightSpriteName = "BoundaryFence_3";
        [SerializeField] private Transform fenceRoot;

        // GameConfig 의 Homestead 맵 치수만 필요 — IHomesteadMapConfig 로 좁게 주입받는다
        // (GameConfig.cs 주석의 "no public field" 규칙).
        private IHomesteadMapConfig mapConfig;
        private IOwnedAreaService ownedArea;
        private IGridCoordinateService grid;
        private PassabilityManager passability;
        private IAssetLoader assetLoader;
        private ISceneReadinessGate readinessGate;

        private Sprite sideSprite;
        private Sprite topSprite;
        private Sprite cornerLeftSprite;
        private Sprite cornerRightSprite;
        private bool subscribedToBounds;

        // Guards against the fence load being kicked twice — once from BeginLoad (the
        // gated login path) and once from Start (any non-Homestead usage). Whichever
        // runs first wins; the other is a no-op.
        private bool loadStarted;

        private readonly List<GameObject> fenceObjects = new List<GameObject>();
        private readonly List<BoundsInt> blockedBounds = new List<BoundsInt>();

        [Inject]
        public void Construct(IOwnedAreaService ownedArea, IGridCoordinateService grid, PassabilityManager passability, IAssetLoader assetLoader, IHomesteadMapConfig mapConfig, ISceneReadinessGate readinessGate)
        {
            this.ownedArea = ownedArea;
            this.grid = grid;
            this.passability = passability;
            this.assetLoader = assetLoader;
            this.mapConfig = mapConfig;
            this.readinessGate = readinessGate;
        }

        /// <summary>
        /// Kicks the owned-area fence-sprite load and registers a readiness token so the
        /// login→Homestead transition waits for the fence before reveal. Called
        /// synchronously from HomesteadLifetimeScope's build callback (the registration
        /// window) so the token is pending before the coordinator awaits the gate.
        /// </summary>
        public void BeginLoad()
        {
            if (loadStarted)
            {
                return;
            }
            loadStarted = true;

            object token = readinessGate != null
                ? readinessGate.RegisterPending("HomesteadFenceBinder")
                : null;
            LoadFenceGatedAsync(token, this.GetCancellationTokenOnDestroy()).Forget();
        }

        private void Start()
        {
            // Fallback kickoff for any non-Homestead usage where no build callback drives
            // BeginLoad. In HomesteadScene the build callback already called BeginLoad in
            // the registration window, so loadStarted is set and this is a no-op.
            BeginLoad();
        }

        // Wraps the fence load with gate reporting. OperationCanceledException is the
        // silent teardown/retry path; any other exception is a hard failure → MarkFailed
        // so the login transition fast-fails (AC6); normal completion (after ApplyAll
        // places the fences) reports MarkReady.
        private async UniTaskVoid LoadFenceGatedAsync(object token, CancellationToken ct)
        {
            try
            {
                await LoadFenceSpritesAsync(ct);

                ownedArea.BoundsChanged += OnBoundsChanged;
                subscribedToBounds = true;
                ApplyAll(ownedArea.CurrentBounds);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (readinessGate != null && token != null)
                {
                    readinessGate.MarkFailed(token, ex);
                }
                return;
            }

            if (readinessGate != null && token != null)
            {
                readinessGate.MarkReady(token);
            }
        }

        // OperationCanceledException is intentionally NOT caught here — it propagates to
        // LoadFenceGatedAsync so a cancel stays the silent path (no MarkReady).
        private async UniTask LoadFenceSpritesAsync(CancellationToken ct)
        {
            sideSprite = await assetLoader.LoadCachedAsync<Sprite>(sideFenceSpriteName, ct);
            topSprite = await assetLoader.LoadCachedAsync<Sprite>(topFenceSpriteName, ct);
            cornerLeftSprite = await assetLoader.LoadCachedAsync<Sprite>(cornerLeftSpriteName, ct);
            cornerRightSprite = await assetLoader.LoadCachedAsync<Sprite>(cornerRightSpriteName, ct);
        }

        private void OnDestroy()
        {
            if (subscribedToBounds && ownedArea != null)
            {
                ownedArea.BoundsChanged -= OnBoundsChanged;
            }
        }

        private void OnBoundsChanged(BoundsInt bounds)
        {
            ClearAll();
            ApplyAll(bounds);
        }

        private void ApplyAll(BoundsInt bounds)
        {
            PlaceFences(bounds);
            BlockOutsideOwnedArea(bounds);
            BlockSeaBand();
        }

        private void BlockOutsideOwnedArea(BoundsInt bounds)
        {
            if (mapConfig == null)
            {
                return;
            }
            int mapSize = mapConfig.MapSideLengthInTiles;

            // SW direction (x < xMin) — full y range, sea overlap is harmless.
            if (bounds.xMin > 0)
            {
                BlockAndTrack(new BoundsInt(0, 0, 0, bounds.xMin, mapSize, 1));
            }

            // NE direction (x >= xMax) — full y range.
            if (bounds.xMax < mapSize)
            {
                BlockAndTrack(new BoundsInt(bounds.xMax, 0, 0, mapSize - bounds.xMax, mapSize, 1));
            }

            // NW direction (y >= yMax) — only within owned x range so the SW/NE
            // strips already cover the corners.
            if (bounds.yMax < mapSize)
            {
                BlockAndTrack(new BoundsInt(bounds.xMin, bounds.yMax, 0, bounds.size.x, mapSize - bounds.yMax, 1));
            }
        }

        // Sea band (tile_15~18) is generated wherever
        //   coastLine - y >= sandSeaBandWidth   ⇒   y < HomesteadSeaBandWidth - HomesteadSandSeaBandWidth + 1
        // so we can block the whole sea region in one SetTilesBlock without
        // querying the tile builder (avoids Start() ordering issues).
        private void BlockSeaBand()
        {
            if (mapConfig == null)
            {
                return;
            }
            int seaYExclusiveMax = mapConfig.SeaBandWidth
                - mapConfig.SandSeaBandWidth + 1;
            if (seaYExclusiveMax <= 0)
            {
                return;
            }
            int mapSize = mapConfig.MapSideLengthInTiles;
            BlockAndTrack(new BoundsInt(0, 0, 0, mapSize, seaYExclusiveMax, 1));
        }

        private void BlockAndTrack(BoundsInt b)
        {
            passability.Block(b);
            blockedBounds.Add(b);
        }

        private void ClearAll()
        {
            foreach (BoundsInt b in blockedBounds)
            {
                passability.Unblock(b);
            }
            blockedBounds.Clear();

            foreach (GameObject go in fenceObjects)
            {
                if (go != null)
                {
                    Destroy(go);
                }
            }
            fenceObjects.Clear();
        }

        private void PlaceFences(BoundsInt bounds)
        {
            // Left border: x = xMin-1, y from yMin to yMax-1 (NW direction on screen)
            for (int y = bounds.yMin; y < bounds.yMax; y++)
            {
                SpawnFence(new Vector3Int(bounds.xMin - 1, y, 0), sideSprite);
            }

            // Right border: x = xMax, y from yMin to yMax-1 (NW direction on screen)
            for (int y = bounds.yMin; y < bounds.yMax; y++)
            {
                SpawnFence(new Vector3Int(bounds.xMax, y, 0), sideSprite);
            }

            // Top border: y = yMax, x from xMin to xMax-1 (NE direction on screen, flipX)
            for (int x = bounds.xMin; x < bounds.xMax; x++)
            {
                SpawnFence(new Vector3Int(x, bounds.yMax, 0), topSprite, flipX: true);
            }

            // Corners: top-left (Fence5) and top-right (Fence3)
            SpawnFence(new Vector3Int(bounds.xMin - 1, bounds.yMax, 0), cornerLeftSprite);
            SpawnFence(new Vector3Int(bounds.xMax, bounds.yMax, 0), cornerRightSprite);
        }

        private void SpawnFence(Vector3Int cell, Sprite sprite, bool flipX = false)
        {
            if (sprite == null)
            {
                return;
            }

            Vector3 worldPos = grid.CellToWorld(cell);
            GameObject go = new GameObject("Fence");
            go.transform.SetParent(fenceRoot != null ? fenceRoot : transform);
            go.transform.position = worldPos;

            SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.flipX = flipX;
            sr.sortingLayerName = SortingLayerUtil.GameplayYSort;
            sr.spriteSortPoint = SpriteSortPoint.Pivot;

            fenceObjects.Add(go);

            BlockAndTrack(new BoundsInt(cell.x, cell.y, 0, 1, 1, 1));
        }
    }
}
