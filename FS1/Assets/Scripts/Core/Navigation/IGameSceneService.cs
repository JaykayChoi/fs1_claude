using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.L2C;

namespace FS1.Core.Navigation
{
    /// <summary>
    /// Failure policy for a gated transition's PRE-REVEAL catch (the only genuine
    /// small policy axis across transitions — the reveal SEQUENCE itself is a
    /// passed-in delegate, not switched on this enum).
    /// </summary>
    public enum TransitionFailureMode
    {
        // Manual in-game nav (Ocean / Homestead button): on timeout/throw, stay on
        // the current scene, show an error toast, hide the overlay, unload the
        // partial destination; a re-tap retries cleanly (AC7).
        StayAndToast,

        // Automatic in-game trigger (port-entry / fleet-arrival): the caller cannot
        // re-tap, so on timeout/throw reveal the destination anyway (brief pop-in
        // acceptable) — an arrival can never strand the player (AC8).
        ProceedAfterTimeout,

        // Login→Homestead: pre-reveal failures rethrow to LoginViewModel (error +
        // retry over the still-present LoginScene cover). Login's existing semantics,
        // preserved unchanged (AC10).
        RethrowToCaller
    }

    public interface IGameSceneService
    {
        void LoadLogin();
        void LoadHomestead();
        void LoadOcean();

        // Gated login→Homestead transition: additive-load HomesteadScene behind the
        // still-visible LoginScene cover, await the scene-readiness gate (all async
        // visual loaders report done), then activate Homestead + unload LoginScene so
        // the reveal is pop-in-free. Takes NO caller token — the coordinator owns its
        // own per-attempt CancellationTokenSource (a caller UI-destroy token firing on
        // LoginScene unload would otherwise skip the input-block clear → soft-lock).
        // Used ONLY by LoginViewModel; the non-login callers use the in-game gated
        // methods below, or the sync LoadHomestead() for non-gated entries.
        UniTask LoadHomesteadAsync();

        // Gated in-game Home→Ocean transition: the persistent loading overlay covers
        // the swap, OceanScene additively loads behind it, and the overlay lifts only
        // after Ocean reports LOCAL-ready (tilemap + landmask + ship seeded + port
        // markers — NOT the /fleet/path round-trip). Manual nav, so StayAndToast on
        // failure. Fire-and-forget from the sync click handler via .Forget().
        UniTask LoadOceanAsync();

        // Gated in-game Ocean→Home transition: same overlay cover, revealed only after
        // the SceneReadinessGate (facilities + Mari + fence) completes. Manual callers
        // (Homestead nav button) pass StayAndToast; automatic callers (port-entry,
        // fleet-arrival) pass ProceedAfterTimeout so an arrival never strands the
        // player. Does NOT touch the login-only HUD-defer / HomesteadRevealed path —
        // the persistent HUD stays alive throughout.
        UniTask LoadHomesteadFromGameAsync(TransitionFailureMode failureMode);

        // Gated in-game transition into PortScene (the UI-only port screen whose default HUD is the
        // Port HUD). Seeds the target port into IPortHudState so PersistentHudCoordinator can show
        // the Port HUD as the PortScene root on reveal, then runs the same overlay-covered gated
        // swap as the other in-game transitions, unloading whichever scene (Ocean or Homestead) is
        // currently active. Manual user entry (port-click / popup-enter / Homestead ocean button),
        // so StayAndToast on failure — a re-tap retries cleanly.
        UniTask LoadPortAsync(CmsPortRow port);

        // Enter (or re-enter) a friend's homestead in read-only "visitor" mode. If the payload has no
        // facilities (Steam release single-player visit returns empty, or a friend with none placed),
        // toast and stay; otherwise seed IFriendVisitState and run a gated FULL RELOAD of
        // HomesteadScene so its fresh HomesteadLifetimeScope builds in visitor mode. Re-visit
        // (already visiting friend A → visit friend B) calls this again: reseed + reload rebuilds
        // into B, clearing A's spawned world.
        UniTask LoadFriendVisitAsync(FriendVisit payload);

        // Leave a friend's homestead and return to the player's OWN homestead: clear
        // IFriendVisitState then gated full-reload HomesteadScene so the fresh scope rebuilds from the
        // untouched singleton Stores (own facilities, own-player systems active again).
        UniTask ReturnFromFriendVisitAsync();
    }
}
