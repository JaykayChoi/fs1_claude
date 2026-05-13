using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace FS1.Core.Assets
{
    public interface IAssetLoader
    {
        UniTask<T> LoadAsync<T>(string address, CancellationToken ct = default)
            where T : UnityEngine.Object;

        UniTask<T> LoadCachedAsync<T>(string address, CancellationToken ct = default)
            where T : UnityEngine.Object;

        // Same as LoadCachedAsync but returns null instead of throwing when the
        // address has no location matching type T. Use for try/fallback patterns
        // (e.g. try Animator, then Sprite) to keep the console clean.
        UniTask<T> TryLoadCachedAsync<T>(string address, CancellationToken ct = default)
            where T : UnityEngine.Object;

        // Returns all sub-assets of type T under the given address (e.g. every
        // Sprite inside a sliced sprite sheet). Backed by Addressables'
        // LoadAssetAsync<IList<T>>; the handle is cached and released by
        // ReleaseAll.
        UniTask<IList<T>> LoadAllAsync<T>(string address, CancellationToken ct = default)
            where T : UnityEngine.Object;

        void Release(string address);
        void ReleaseCached(string address);
        void ReleaseAll();
    }
}
