using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace FS1.Core.Assets
{
    public sealed class AddressablesAssetLoader : IAssetLoader, IDisposable
    {
        private readonly Dictionary<string, AsyncOperationHandle> handles = new();
        private readonly Dictionary<string, AsyncOperationHandle> cachedHandles = new();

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
            await handle.ToUniTask(cancellationToken: ct);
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
        }

        public void Dispose() => ReleaseAll();
    }
}
