using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;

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

        // Shared fallback texture address. When a NON-EMPTY icon address fails
        // to resolve, LoadIconAsync degrades to this so the UI shows a
        // placeholder instead of a blank box. An empty/null address still
        // returns null (callers use that to mean "no icon"). This is the one
        // and only fallback choke point: ItemIconView.Bind and
        // AddressablesAssetLoader must NOT substitute a fallback, because their
        // null returns are load-bearing contracts (empty grade box / Texture2D→
        // Sprite fall-through / facility PlaceholderSprites).
        private const string FallbackAddress = "Icon_Fallback";

        // Addresses confirmed to have NO registered Texture2D location (e.g. CMS images not yet
        // added — guild emblems, etc.). Loading such a key with Addressables.LoadAssetAsync throws
        // AND logs an InvalidKeyException to the console; caching the "known missing" verdict lets
        // LoadCachedAsync short-circuit straight to the fallback on every later request without a
        // second locations query.
        private readonly HashSet<string> knownMissing = new();

        /// <summary>
        /// Load an item icon as Texture2D. Returns the cached texture if
        /// already loaded; otherwise issues a new Addressables load and caches
        /// the handle. Returns null for empty/null addresses. A non-empty
        /// address that fails to resolve degrades to the shared
        /// <see cref="FallbackAddress"/> texture, so a missing icon renders a
        /// placeholder rather than a blank box.
        /// </summary>
        public async UniTask<Texture2D> LoadIconAsync(string address, CancellationToken ct = default)
        {
            // Empty/null means "no icon" by contract — callers pass it
            // deliberately and Bind(null) draws the empty grade box. Never
            // substitute the fallback here or intentional empty slots fill up.
            if (string.IsNullOrEmpty(address))
            {
                return null;
            }

            Texture2D texture = await LoadCachedAsync(address, ct);
            if (texture != null)
            {
                return texture;
            }

            // The requested (non-empty) address failed to resolve. Degrade to
            // the shared fallback — but guard recursion when the fallback
            // address itself is missing (return null → blank box).
            if (address == FallbackAddress)
            {
                return null;
            }

            return await LoadCachedAsync(FallbackAddress, ct);
        }

        /// <summary>
        /// Load a single Addressables Texture2D by address, caching the handle.
        /// Returns null when the address has no matching Texture2D (failed
        /// load) so the caller can fall back; re-throws
        /// <see cref="OperationCanceledException"/> so cancellation still
        /// propagates. A failed handle is kept cached to avoid re-issuing a
        /// doomed load every frame.
        /// </summary>
        private async UniTask<Texture2D> LoadCachedAsync(string address, CancellationToken ct)
        {
            // A previously-confirmed-missing address short-circuits to the fallback (return null)
            // without re-querying locations or re-issuing a doomed load.
            if (knownMissing.Contains(address))
            {
                return null;
            }

            if (cache.TryGetValue(address, out AsyncOperationHandle<Texture2D> existing))
            {
                if (existing.IsValid())
                {
                    // A previously-failed handle stays cached; its Result is
                    // null, which the caller reads as "resolve failed".
                    if (existing.Status == AsyncOperationStatus.Failed)
                    {
                        return null;
                    }

                    await existing.ToUniTask(cancellationToken: ct);
                    return existing.Result;
                }

                // Handle was invalidated externally — remove stale entry.
                cache.Remove(address);
            }

            // Pre-check that the address actually has a registered Texture2D location. Passing an
            // unknown key to Addressables.LoadAssetAsync both throws AND logs an InvalidKeyException
            // (Addressables logs it internally even when the caller catches it); the locations query
            // fails QUIETLY. A CMS image not yet added (e.g. a guild emblem) takes this path and
            // degrades to the FallbackSprite with no console spam.
            AsyncOperationHandle<IList<IResourceLocation>> locHandle =
                Addressables.LoadResourceLocationsAsync(address, typeof(Texture2D));
            try
            {
                await locHandle.ToUniTask(cancellationToken: ct);
            }
            catch (OperationCanceledException)
            {
                if (locHandle.IsValid())
                {
                    Addressables.Release(locHandle);
                }
                throw;
            }
            bool hasLocation = locHandle.Status == AsyncOperationStatus.Succeeded
                && locHandle.Result != null && locHandle.Result.Count > 0;
            if (locHandle.IsValid())
            {
                Addressables.Release(locHandle);
            }
            if (!hasLocation)
            {
                knownMissing.Add(address);
                return null;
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
            catch (Exception)
            {
                // Load failure (e.g. InvalidKeyException for an unknown
                // address). Keep the failed handle cached so we don't re-issue
                // a doomed load; return null so LoadIconAsync can fall back.
                return null;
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
