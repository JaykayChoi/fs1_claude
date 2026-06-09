using FS1.Core.Base;

namespace FS1.Models.Application
{
    // Single-concern Application State: is a scripted cinematic presentation currently
    // running? It carries exactly one ReactiveProperty<bool> with trivial mutation, so per
    // CLIENT_RULE "State convention slimming" the read-only interface, writable interface,
    // and sealed class all live in this one file.
    //
    // Why this state exists: the persistent HUD does NOT exist pre-reveal — it is created
    // AT reveal by ProjectLifetimeScope.OnHomesteadRevealed. To keep the HUD hidden during
    // the MQ1 fleet-arrival cinematic we DEFER that creation rather than hide an existing
    // HUD. OnHomesteadRevealed reads IsActive at reveal: if active it subscribes once to the
    // IsActive false-edge and creates the HUD only when the cinematic exits (Option A in the
    // plan). The MQ1 runner sets IsActive true pre-reveal (in its atomic commit) and false
    // on every exit path (PlayAsync finally / Dispose / rollback), so the deferred HUD is
    // always eventually created — leak-proof across cancel / scene-unload / exception.

    /// <summary>
    /// Read-only face for ViewModels / Scene Binders / the App composition root.
    /// </summary>
    public interface IReadOnlyCinematicPresentationState
    {
        /// <summary>
        /// True while a scripted cinematic presentation owns the screen (input locked,
        /// HUD deferred). Raises ValueChanged only on an actual change, so the
        /// false→true→false edges the HUD-deferral relies on are clean.
        /// </summary>
        IReadOnlyReactiveProperty<bool> IsActive { get; }
    }

    /// <summary>
    /// Writable face for Application Services (here: the MQ1 cinematic runner, which is a
    /// scene-scoped orchestrator that mutates this Singleton App State through this interface).
    /// </summary>
    public interface ICinematicPresentationState : IReadOnlyCinematicPresentationState
    {
        void SetActive(bool active);
    }

    public sealed class CinematicPresentationState : ICinematicPresentationState
    {
        private readonly ReactiveProperty<bool> isActive = new ReactiveProperty<bool>(false);

        public IReadOnlyReactiveProperty<bool> IsActive => isActive;

        public void SetActive(bool active)
        {
            isActive.Value = active;
        }
    }
}
