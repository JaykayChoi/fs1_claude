using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace FS1.Core.Assets
{
    /// <summary>
    /// Loads item icons as Texture2D via Addressables with caching.
    /// Dedicated to UI Toolkit icon loading — callers get Texture2D
    /// (not Sprite) because <c>style.backgroundImage</c> requires it.
    /// </summary>
    public interface IItemIconService
    {
        UniTask<Texture2D> LoadIconAsync(string address, CancellationToken ct = default);
    }
}
