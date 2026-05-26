using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace FS1.Core.Assets
{
    /// <summary>
    /// Addressables-backed item icon loader. Caches
    /// <see cref="AsyncOperationHandle{T}"/> by address so repeated
    /// requests for the same icon reuse the same handle (and therefore
    /// the same Texture2D). Implements <see cref="IDisposable"/> to
    /// release all handles on container teardown.
    /// </summary>
    public sealed class ItemIconService : IItemIconService, IDisposable
    {
        // Keyed by Addressables address (e.g. "Item_Gold").
        // The handle owns the Texture2D lifetime — releasing the handle
        // unloads the texture.
        private readonly Dictionary<string, AsyncOperationHandle<Texture2D>> cache = new();

        /// <summary>
        /// Load an item icon as Texture2D. Returns the cached texture if
        /// already loaded; otherwise issues a new Addressables load and
        /// caches the handle. Returns null for empty/null addresses.
        /// </summary>
        public async UniTask<Texture2D> LoadIconAsync(string address, CancellationToken ct = default)
        {
            if (string.IsNullOrEmpty(address))
            {
                return null;
            }

            // Return cached result if already loaded.
            if (cache.TryGetValue(address, out AsyncOperationHandle<Texture2D> existing))
            {
                if (existing.IsValid())
                {
                    await existing.ToUniTask(cancellationToken: ct);
                    return existing.Result;
                }

                // Handle was invalidated externally — remove stale entry.
                cache.Remove(address);
            }

            AsyncOperationHandle<Texture2D> handle = Addressables.LoadAssetAsync<Texture2D>(address);
            cache[address] = handle;

            try
            {
                await handle.ToUniTask(cancellationToken: ct);
            }
            catch (OperationCanceledException)
            {
                Addressables.Release(handle);
                cache.Remove(address);
                throw;
            }

            return handle.Result;
        }

        /// <summary>
        /// Release all cached Addressables handles. Called by VContainer
        /// on container teardown via IDisposable registration.
        /// </summary>
        public void Dispose()
        {
            foreach (KeyValuePair<string, AsyncOperationHandle<Texture2D>> kv in cache)
            {
                if (kv.Value.IsValid())
                {
                    Addressables.Release(kv.Value);
                }
            }

            cache.Clear();
        }
    }
}
