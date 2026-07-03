using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace FS1.Core.Assets
{
    // IAssetLoader impl backed by Addressables. Tracks live handles in three separate
    // dictionaries — handles (LoadAsync, released per-address via Release), cachedHandles
    // (LoadCachedAsync/TryLoadCachedAsync, meant to stay resident and released only via
    // ReleaseCached), subAssetHandles (LoadAllAsync, sub-asset lists e.g. a sliced sprite
    // sheet) — each has distinct release semantics, so loading the same address through
    // two different APIs must not collide in one shared key-space. ReleaseAll tears down
    // all three at once (scene/session teardown).
    public sealed class AddressablesAssetLoader : IAssetLoader, IDisposable
    {
        private readonly Dictionary<string, AsyncOperationHandle> handles = new();
        private readonly Dictionary<string, AsyncOperationHandle> cachedHandles = new();
        private readonly Dictionary<string, AsyncOperationHandle> subAssetHandles = new();

        public async UniTask<T> LoadAsync<T>(string address, CancellationToken ct = default)
            where T : UnityEngine.Object
        {
            if (handles.TryGetValue(address, out var existing) && existing.IsValid())
            {
                await existing.ToUniTask(cancellationToken: ct);
                return existing.Result as T;
            }

            var handle = Addressables.LoadAssetAsync<T>(address);
            handles[address] = handle;
            try
            {
                await handle.ToUniTask(cancellationToken: ct);
            }
            catch (OperationCanceledException)
            {
                Addressables.Release(handle);
                handles.Remove(address);
                throw;
            }
            return handle.Result;
        }

        public async UniTask<T> LoadCachedAsync<T>(string address, CancellationToken ct = default)
            where T : UnityEngine.Object
        {
            if (cachedHandles.TryGetValue(address, out var existing) && existing.IsValid())
            {
                await existing.ToUniTask(cancellationToken: ct);
                return existing.Result as T;
            }

            var handle = Addressables.LoadAssetAsync<T>(address);
            cachedHandles[address] = handle;
            try
            {
                await handle.ToUniTask(cancellationToken: ct);
            }
            catch (OperationCanceledException)
            {
                // Same cleanup as LoadAsync/TryLoadCachedAsync: a cancelled load
                // must not leave an untracked live handle in the cache — the
                // caller never learned the address loaded, so it would never
                // call ReleaseCached for it (e.g. the prologue skip button
                // cancelling mid-preload).
                Addressables.Release(handle);
                cachedHandles.Remove(address);
                throw;
            }
            return handle.Result;
        }

        public async UniTask<T> TryLoadCachedAsync<T>(string address, CancellationToken ct = default)
            where T : UnityEngine.Object
        {
            if (cachedHandles.TryGetValue(address, out var existing) && existing.IsValid())
            {
                await existing.ToUniTask(cancellationToken: ct);
                return existing.Result as T;
            }

            var locations = await Addressables.LoadResourceLocationsAsync(address, typeof(T))
                .ToUniTask(cancellationToken: ct);
            if (locations == null || locations.Count == 0)
            {
                return null;
            }

            var handle = Addressables.LoadAssetAsync<T>(address);
            cachedHandles[address] = handle;
            try
            {
                await handle.ToUniTask(cancellationToken: ct);
            }
            catch (OperationCanceledException)
            {
                Addressables.Release(handle);
                cachedHandles.Remove(address);
                throw;
            }
            return handle.Result;
        }

        public async UniTask<IList<T>> LoadAllAsync<T>(string address, CancellationToken ct = default)
            where T : UnityEngine.Object
        {
            if (subAssetHandles.TryGetValue(address, out var existing) && existing.IsValid())
            {
                await existing.ToUniTask(cancellationToken: ct);
                return existing.Result as IList<T>;
            }

            var handle = Addressables.LoadAssetAsync<IList<T>>(address);
            subAssetHandles[address] = handle;
            try
            {
                await handle.ToUniTask(cancellationToken: ct);
            }
            catch (OperationCanceledException)
            {
                Addressables.Release(handle);
                subAssetHandles.Remove(address);
                throw;
            }
            return handle.Result;
        }

        public void Release(string address)
        {
            if (handles.TryGetValue(address, out var handle))
            {
                if (handle.IsValid())
                {
                    Addressables.Release(handle);
                }
                handles.Remove(address);
            }
        }

        public void ReleaseCached(string address)
        {
            if (cachedHandles.TryGetValue(address, out var handle))
            {
                if (handle.IsValid())
                {
                    Addressables.Release(handle);
                }
                cachedHandles.Remove(address);
            }
        }

        public void ReleaseAll()
        {
            foreach (var kv in handles)
            {
                if (kv.Value.IsValid())
                {
                    Addressables.Release(kv.Value);
                }
            }
            handles.Clear();

            foreach (var kv in cachedHandles)
            {
                if (kv.Value.IsValid())
                {
                    Addressables.Release(kv.Value);
                }
            }
            cachedHandles.Clear();

            foreach (var kv in subAssetHandles)
            {
                if (kv.Value.IsValid())
                {
                    Addressables.Release(kv.Value);
                }
            }
            subAssetHandles.Clear();
        }

        public void Dispose() => ReleaseAll();
    }
}
