using System;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Features
{
    /// <summary>
    /// Toggleable red mesh overlay showing every blocked tile around the
    /// player. State lives here (not on the command or the MonoBehaviour) so
    /// the persistent-singleton console can elevate to Persistent HUD without
    /// leaking scene-bound GameObject refs across scene transitions.
    /// </summary>
    public interface ICollisionOverlayFeature
    {
        bool IsEnabled { get; }
        void SetEnabled(bool enabled, Action<string> log);
    }
}
#endif
