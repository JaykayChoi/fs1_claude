using System;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Features
{
    /// <summary>
    /// Toggleable red circle (LineRenderer) tracking the player's
    /// CircleCollider2D in world space. State lives here so the persistent
    /// console can elevate to Persistent HUD without leaking GameObject refs
    /// across scene transitions.
    /// </summary>
    public interface IColliderVisualizerFeature
    {
        bool IsEnabled { get; }
        void SetEnabled(bool enabled, Action<string> log);
    }
}
#endif
