using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace FS1.Core.Assets
{
    // Addressables-backed asset loading port injected wherever runtime code loads an
    // asset (Resources.Load is forbidden in runtime code — CLIENT_RULE §2 Asset Folder
    // Policy). LoadAsync is a one-shot load released by the caller via Release(address);
    // LoadCachedAsync is for assets meant to stay resident across many callers/scenes and
    // is released only via ReleaseCached(address) — the two APIs track separate handle
    // sets, so loading the same address through both keeps two independent live handles.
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
