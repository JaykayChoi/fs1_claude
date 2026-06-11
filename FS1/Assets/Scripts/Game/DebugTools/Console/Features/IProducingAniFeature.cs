using System;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Features
{
    /// <summary>
    /// Toggleable client-side override that forces EVERY facility visual into
    /// the production-idle look (chimney smoke on + production_idle animator
    /// state). Pure presentation hook — Store and server state are never
    /// written; turning it off restores each visual's store-driven state.
    /// </summary>
    public interface IProducingAniFeature
    {
        bool IsEnabled { get; }
        void Toggle(Action<string> log);
    }
}
#endif
