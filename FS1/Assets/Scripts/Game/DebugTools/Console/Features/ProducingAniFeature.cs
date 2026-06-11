using System;
using FS1.Game.World.Homestead;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Features
{
    /// <summary>
    /// State owner for the `producingani` toggle. The actual hook lives in
    /// FacilityProductionVisual.DevSetForceProducingAll — a static flag the
    /// visual folds into its applied state — so facilities spawned WHILE the
    /// override is on come up forced too, and dropping it snaps every visual
    /// back to the real IsProducing-driven state without a store refresh.
    /// Holds only a bool (no scene objects), but still resets on scene change
    /// per the cross-scene state policy: a new scene starts neutral.
    /// </summary>
    public sealed class ProducingAniFeature : IProducingAniFeature, IConsoleSceneObserver
    {
        private bool enabled;

        public bool IsEnabled => enabled;

        public void Toggle(Action<string> log)
        {
            enabled = !enabled;
            int count = FacilityProductionVisual.DevSetForceProducingAll(enabled);
            log?.Invoke(enabled
                ? $"producingani ON — {count} facility visual(s) forced to production idle (client-side only)."
                : $"producingani OFF — {count} facility visual(s) restored to store-driven state.");
        }

        public void OnActiveSceneChanged(string fromSceneName, string toSceneName)
        {
            // The forced visuals died with the scene; clear the static flag so
            // the next scene's spawns start from their real producing state.
            enabled = false;
            FacilityProductionVisual.DevSetForceProducingAll(false);
        }
    }
}
#endif
