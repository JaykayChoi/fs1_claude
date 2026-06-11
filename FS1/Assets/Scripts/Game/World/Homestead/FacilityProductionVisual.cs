using UnityEngine;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Producing/idle visual switch attached by FacilitySpawner to every USER-OWNED
    /// facility instance (CMS default scenery never gets one — it has no production
    /// state and stays idle by design). Holds the two visual handles the producing
    /// state drives and nothing else:
    ///   - the chimney smoke child (smoke is the production-idle marker: active only
    ///     while producing),
    ///   - the root Animator, when its controller follows the idle/production_idle
    ///     two-state convention (e.g. Facility_CharcoalKiln) — single-state animator
    ///     facilities and static-sprite facilities simply skip the state switch.
    ///
    /// The producing decision itself lives in IFacilityStore.IsProducing — this
    /// component is a dumb sink: FacilitySpawner re-evaluates the predicate on
    /// FacilityStore.Loaded / FacilityUpdated / ItemStore.ItemsChanged and pushes
    /// the result here.
    /// </summary>
    public sealed class FacilityProductionVisual : MonoBehaviour
    {
        // Animator state-name convention for production-capable facility
        // controllers: a default "idle" state (non-producing look) and a
        // "production_idle" loop (producing look). Builders that generate facility
        // controllers (FacilityProductionIdleAssetBuilder) must use exactly these
        // names — the switch below resolves states by hash.
        public const string IdleStateName = "idle";
        public const string ProductionIdleStateName = "production_idle";

        private static readonly int IdleStateHash = Animator.StringToHash(IdleStateName);
        private static readonly int ProductionIdleStateHash =
            Animator.StringToHash(ProductionIdleStateName);

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // Dev-only global override (the `producingani` console command): while
        // true, EVERY visual renders the producing look regardless of the
        // store-driven state pushed into SetProducing. Purely client-side —
        // the pushed DATA state keeps flowing into lastProducing underneath,
        // so dropping the override snaps each visual back to its real state
        // without needing a store refresh. Static (not per-instance) so spawns
        // that happen while the override is on come up forced too.
        private static bool forceProducingAll;
#endif

        private FacilitySmoke smoke;
        private Animator animator;
        private bool hasIdleStatePair;

        // Last pushed DATA state; null until the first SetProducing so the
        // initial apply always takes effect.
        private bool? lastProducing;

        // What the smoke/animator currently shows (data state combined with the
        // dev override). The early-out on this matters because refreshes fire on
        // every ItemsChanged — without it each refresh would Play() the same
        // state from t=0 and visibly restart the loop.
        private bool? appliedProducing;

        /// <summary>
        /// Wires the visual handles right after spawn. Either may be null (a
        /// facility without a chimney category has no smoke; a static-sprite
        /// facility has no animator). The animator participates only when BOTH
        /// convention states exist on layer 0 — a legacy single-state controller
        /// (deco trees) keeps playing its own loop untouched.
        /// </summary>
        public void Initialize(FacilitySmoke smoke, Animator animator)
        {
            this.smoke = smoke;
            this.animator = animator;
            hasIdleStatePair = animator != null
                && animator.HasState(0, IdleStateHash)
                && animator.HasState(0, ProductionIdleStateHash);
        }

        public void SetProducing(bool producing)
        {
            if (lastProducing == producing)
            {
                return;
            }
            lastProducing = producing;
            Apply();
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>
        /// Dev console hook (`producingani`): force/release the producing look
        /// on every live visual. Returns how many instances were re-applied so
        /// the command can echo it. Touches only the visuals — Store/server
        /// state is never written.
        /// </summary>
        public static int DevSetForceProducingAll(bool enabled)
        {
            forceProducingAll = enabled;
            FacilityProductionVisual[] visuals = UnityEngine.Object
                .FindObjectsByType<FacilityProductionVisual>(FindObjectsSortMode.None);
            foreach (FacilityProductionVisual visual in visuals)
            {
                visual.Apply();
            }
            return visuals.Length;
        }
#endif

        // Resolves the effective look (data state + dev override) and pushes it
        // into the smoke child / animator only when it actually changed.
        private void Apply()
        {
            bool effective = lastProducing ?? false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (forceProducingAll)
            {
                effective = true;
            }
#endif
            if (appliedProducing == effective)
            {
                return;
            }
            appliedProducing = effective;

            if (smoke != null)
            {
                smoke.gameObject.SetActive(effective);
            }
            if (hasIdleStatePair)
            {
                // Hard Play (no transition): the production flip is a discrete
                // data-state change, not a blended motion; restarting the target
                // loop at t=0 keeps repeated flips deterministic.
                animator.Play(effective ? ProductionIdleStateHash : IdleStateHash, 0, 0f);
            }
        }
    }
}
