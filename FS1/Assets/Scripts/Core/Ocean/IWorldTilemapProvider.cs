using Cysharp.Threading.Tasks;

namespace FS1.Core.Ocean
{
    /// <summary>
    /// Shared singleton that provides a lazily-loaded, cleaned WorldTilemapData.
    ///
    /// Why this exists: both the Ocean scene (OceanSceneManager, rendering + pathfinding)
    /// and the localbackend Fleet backend (LocalFleetBackend, Phase 2) need the same cleaned
    /// tilemap. Previously OceanSceneManager loaded and cleaned it privately; that made
    /// the Backend layer unable to share it without a circular dependency on FS1.Game.Ocean.
    ///
    /// The provider encapsulates:
    ///   1. Loading "worldTilemap.bytes" via IAssetLoader (Addressables).
    ///   2. Running OceanReachability.MarkInlandWaterAsLand — the one-time ~300ms flood-fill
    ///      that collapses inland lakes to land so pathfinding and rendering see a single
    ///      connected ocean component.
    ///   3. Caching the result so subsequent calls are O(1) and the cleanup runs only once.
    ///   4. Serializing concurrent first-callers with a SemaphoreSlim so two simultaneous
    ///      GetAsync() do not double-load (mirrors LocalBackend.EnsureOpenAsync pattern).
    ///
    /// The interface is un-gated (no #if) so both Game and Backend builds resolve it from
    /// the DI container. Registered as Singleton in ProjectLifetimeScope.
    /// </summary>
    public interface IWorldTilemapProvider
    {
        /// <summary>
        /// Returns the cleaned WorldTilemapData. Loads and cleans on first call;
        /// returns the cached instance on subsequent calls. Safe to call concurrently.
        /// </summary>
        UniTask<WorldTilemapData> GetAsync();
    }
}
