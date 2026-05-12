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

        void Release(string address);
        void ReleaseCached(string address);
        void ReleaseAll();
    }
}
