#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console
{
    /// <summary>
    /// Opt-in interface for any console-side service (typically an I*Feature
    /// holding scene-bound state) that needs to be notified when Unity's
    /// active scene changes. ConsoleSceneObserver subscribes to
    /// SceneManager.activeSceneChanged in one place and fans out here.
    /// </summary>
    /// <remarks>
    /// Payload is string-only (not UnityEngine.Scene) so EditMode unit tests
    /// can drive the handler without a live scene.
    /// </remarks>
    public interface IConsoleSceneObserver
    {
        void OnActiveSceneChanged(string fromSceneName, string toSceneName);
    }
}
#endif
