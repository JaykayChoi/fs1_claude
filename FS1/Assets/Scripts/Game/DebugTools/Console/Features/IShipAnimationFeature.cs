using System;
using Cysharp.Threading.Tasks;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Features
{
    /// <summary>
    /// Plays the one-shot "ship sails in to the dock" cinematic for the
    /// <c>shipani</c> console command. Owns all scene-bound state (the temporary
    /// moving-ship GameObject, the in-flight cancellation token, and the
    /// reference to the docked ship's renderer it hides), so the persistent
    /// singleton console never holds a scene-tied ref across a scene change
    /// (CONSOLE_COMMAND.md "Add a stateful command").
    /// </summary>
    public interface IShipAnimationFeature
    {
        /// <summary>True while a cinematic is in progress (re-entry guard).</summary>
        bool IsRunning { get; }

        /// <summary>
        /// Hide the docked ship (DefaultFacility no 3), slide a temporary
        /// <c>Facility_Ship_2</c> sprite straight down the dock's grid row (fixed
        /// cellY, starting a fixed number of tiles out along +cellX — i.e. from far
        /// up-right on screen, camera-independent) to the docked ship's exact
        /// position over <paramref name="durationSeconds"/> seconds, then destroy
        /// the temporary ship and re-show the docked ship. No-op (logs) if already
        /// running or if required scene objects are missing.
        /// </summary>
        UniTask PlayAsync(float durationSeconds, Action<string> log);
    }
}
#endif
