#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console
{
    /// <summary>
    /// Opt-in interface for console-side services that need a per-frame tick
    /// (e.g. PosLog polling, collider visualizer refresh). The persistent
    /// ConsoleCommand MonoBehaviour invokes Tick on each registered tickable
    /// from its own Update — features themselves are not MonoBehaviours.
    /// </summary>
    /// <remarks>
    /// Times are unscaled (<c>Time.unscaledTime</c> / <c>Time.unscaledDeltaTime</c>)
    /// so debug polling keeps running during game pause / hit-stop / timeScale
    /// changes.
    /// </remarks>
    public interface IConsoleTickable
    {
        void Tick(float unscaledTime, float unscaledDeltaTime);
    }
}
#endif
