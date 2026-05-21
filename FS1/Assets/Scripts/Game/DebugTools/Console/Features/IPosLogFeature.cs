using System;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Features
{
    /// <summary>
    /// Toggleable per-frame logger that prints the player's foot world
    /// position, the surrounding 5x5 cell blocked map, and Physics2D contacts.
    /// State lives here; the per-frame work happens in Tick driven by the
    /// persistent ConsoleCommand MonoBehaviour.
    /// </summary>
    public interface IPosLogFeature
    {
        bool IsEnabled { get; }
        void SetEnabled(bool enabled, Action<string> log);
    }
}
#endif
