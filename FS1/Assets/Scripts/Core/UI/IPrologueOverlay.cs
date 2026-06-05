using System.Threading;
using Cysharp.Threading.Tasks;

namespace FS1.Core.UI
{
    /// <summary>
    /// Narrow interface of the persistent prologue cutscene overlay
    /// (<c>FS1.Views.Prologue.PrologueOverlay</c>, the LoadingOverlay ownership
    /// pattern — and like <see cref="ILoadingOverlay"/>, the interface lives in
    /// Core.UI so the consumer (LoginViewModel's post-login gating branch) never
    /// depends on the Views namespace).
    /// </summary>
    public interface IPrologueOverlay
    {
        /// <summary>
        /// Plays the full PRD sequence (3 title cards + 5 image cuts, ~18.85s,
        /// auto-play, no input). Fades in over whatever is on screen (the
        /// still-loaded LoginScene) and RETURNS WITH THE FINAL BLACK FRAME STILL
        /// COVERING the screen — the caller loads HomesteadScene beneath it and
        /// then calls <see cref="FadeOutAndHideAsync"/> after the reveal.
        /// Throws on playback failure (asset load etc.); the caller's failure
        /// containment hides the overlay and proceeds to Homestead regardless.
        /// </summary>
        UniTask PlayAsync(CancellationToken ct);

        /// <summary>
        /// Fades the retained black cover out and tears the overlay down
        /// (releases the 5 cut textures, clears backgroundImage references,
        /// hides the root). Call after the Homestead reveal completes.
        /// </summary>
        UniTask FadeOutAndHideAsync();

        /// <summary>
        /// Immediate teardown + hide with no fade — the failure-containment
        /// exit (a broken cutscene must never block game entry).
        /// </summary>
        void HideImmediate();
    }
}
