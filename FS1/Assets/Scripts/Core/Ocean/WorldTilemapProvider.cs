using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Core.Assets;
using UnityEngine;

namespace FS1.Core.Ocean
{
    /// <summary>
    /// Default implementation of IWorldTilemapProvider. Loaded via VContainer singleton.
    ///
    /// Load/clean sequence (mirrors what OceanSceneManager did before Phase 1):
    ///   1. LoadCachedAsync&lt;TextAsset&gt;("worldTilemap") via IAssetLoader (Addressables).
    ///      Using LoadCachedAsync so the handle is retained and the asset stays loaded as
    ///      long as the container lives — consistent with how OceanSceneManager loaded it.
    ///   2. OceanReachability.MarkInlandWaterAsLand(bytes): one-time ~300ms BFS flood-fill
    ///      that sets all water tiles outside the largest connected ocean component to the
    ///      land threshold. CRITICAL: without this pass, inland lakes are navigable, A*
    ///      picks them as targets, and !IsLand on the cleaned map no longer equals
    ///      IsReachableMainSea — the reachability gate used by LocalFleetBackend breaks.
    ///   3. Wrap in WorldTilemapData and cache. The cleaned bytes are byte-identical to
    ///      what OceanSceneManager built with `new WorldTilemapData(cleanedBytes)`.
    ///
    /// Concurrency: a SemaphoreSlim(1,1) serializes the first-load so two concurrent
    /// GetAsync() calls don't both run the expensive MarkInlandWaterAsLand pass. After
    /// the first load the cached reference is returned directly without the semaphore.
    /// This mirrors LocalBackend.EnsureOpenAsync's serialized-first-open pattern.
    /// </summary>
    public sealed class WorldTilemapProvider : IWorldTilemapProvider
    {
        private const string WorldTilemapAddress = "worldTilemap";

        private readonly IAssetLoader assetLoader;

        // The semaphore gates concurrent first-callers so the expensive
        // MarkInlandWaterAsLand pass runs exactly once. Released immediately
        // after the cache is populated on the first call.
        private readonly SemaphoreSlim loadLock = new SemaphoreSlim(1, 1);

        // Cached result. Written once under the lock, then read lock-free.
        // volatile ensures the write is visible to all threads after the lock
        // is released (the lock itself is sufficient on CLR, but volatile
        // makes the intent explicit and guards against compiler reordering).
        private volatile WorldTilemapData cached;

        public WorldTilemapProvider(IAssetLoader assetLoader)
        {
            this.assetLoader = assetLoader;
        }

        public async UniTask<WorldTilemapData> GetAsync()
        {
            // Fast path: already loaded. Check before acquiring the lock to
            // avoid semaphore overhead on every subsequent call.
            if (cached != null)
            {
                return cached;
            }

            // Slow path: first caller (or concurrent first callers). Serialize
            // so only one thread runs the load + clean pipeline.
            await loadLock.WaitAsync();
            try
            {
                // Double-check inside the lock — another caller may have
                // completed the load while we were waiting.
                if (cached != null)
                {
                    return cached;
                }

                // Load the raw tilemap bytes from Addressables. LoadCachedAsync
                // retains the handle so the asset stays loaded as long as the
                // container lives (matching OceanSceneManager's original pattern).
                TextAsset tilemapAsset = await assetLoader.LoadCachedAsync<TextAsset>(
                    WorldTilemapAddress);

                if (tilemapAsset == null)
                {
                    // Log a fatal error and return null; callers guard against null.
                    Debug.LogError(
                        "[WorldTilemapProvider] 'worldTilemap' not found at Addressables " +
                        "address 'worldTilemap'. Ocean pathfinding and rendering will fail.");
                    return null;
                }

                // CRITICAL: run MarkInlandWaterAsLand before wrapping. This single-pass
                // BFS sets all water tiles outside the largest connected ocean component
                // to the land threshold (~300ms on mid-range hardware, one-time cost).
                //
                // Why it MUST happen here (not in GetAsync callers):
                //   - OceanSceneManager uses !IsLand as "navigable" for rendering.
                //   - LocalFleetBackend (Phase 2) uses !IsLand as the O(1) reachability
                //     gate (equivalent to go's IsReachableMainSea). Without cleaning, tiles
                //     in inland lakes pass !IsLand and the fleet accepts them as targets.
                //   - Both callers share this singleton, so the cleaning runs once for both.
                byte[] cleanedBytes = OceanReachability.MarkInlandWaterAsLand(
                    tilemapAsset.bytes);

                // Wrap the cleaned bytes. The result is byte-identical to what
                // OceanSceneManager previously built with `new WorldTilemapData(cleanedBytes)`.
                cached = new WorldTilemapData(cleanedBytes);
                return cached;
            }
            finally
            {
                // Always release the lock, even on exception, so callers never deadlock.
                loadLock.Release();
            }
        }
    }
}
