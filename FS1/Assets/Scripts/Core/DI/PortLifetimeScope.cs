using FS1.Game.Port;
using VContainer;
using VContainer.Unity;

namespace FS1.Core.DI
{
    // Child LifetimeScope for PortScene (the UI-only foreign-port screen). Inherits
    // ProjectLifetimeScope (Stores, Application State/Services, persistent UI). PortScene has no
    // async visual loader of its own, so this scope registers ONLY the quest-presentation plumbing:
    // the PortQuestEntryPoint (fires OnSceneReady/OnSceneExited(Port)) and the two Port guided steps.
    // The scene's parentReference.TypeName must equal "FS1.Core.DI.ProjectLifetimeScope".
    //
    // All three are registered via RegisterEntryPoint<T>(Lifetime.Scoped), NOT plain Register — the
    // steps implement IInitializable (Initialize → pipeline.Register(this)), so a plain Register would
    // never call Initialize and the guide would silently never fire (DI_GUIDE §7 Rule 4). Mirrors
    // OceanLifetimeScope's RegisterEntryPoint of OceanQuestEntryPoint + the Ocean step.
    public sealed class PortLifetimeScope : LifetimeScope
    {
        protected override void Configure(IContainerBuilder builder)
        {
            // Port readiness gate 완료 후 OnSceneReady(SceneKey.Port) 를 발화하는 진입점
            // (Homestead/OceanQuestEntryPoint 의 미러). IAsyncStartable: gate 완료(Port 는 로더가
            // 없어 zero-pending → 즉시 완료) 후 호출. IDisposable: 씬 언로드 시 OnSceneExited(Port).
            builder.RegisterEntryPoint<PortQuestEntryPoint>(Lifetime.Scoped);

            // MQ5-final guided step — PORT HALF (reward claim). CanRun gates on MainQuestNos.SailToPort
            // + SceneKey.Port. Highlights the quest section to claim the arrival reward; ends when the
            // claim flips Rewarded (or the scene exits). Its Dispose is the scene-unload blocker-release
            // backstop.
            builder.RegisterEntryPoint<Mq5PortClaimPresentationStep>(Lifetime.Scoped);

            // MQ6 guided-enter-inn step. CanRun gates on MainQuestNos.EnterInn + SceneKey.Port. Fires
            // after MQ6's start dialogue closes in Port; highlights the 여관 button until the player
            // enters the inn (EnterInn → auto-finish). Its Dispose is the blocker-release backstop.
            builder.RegisterEntryPoint<Mq6EnterInnPresentationStep>(Lifetime.Scoped);

            // MQ7 guided-hire-crew step (multi-stage, self-healing). CanRun gates on
            // MainQuestNos.HireCrew + SceneKey.Port. Fires after MQ7's start dialogue closes over the
            // inn popup; funnels 고용하기 → inn 닫기 → quest section (claim) by live (hired, innOpen)
            // state. Its Dispose is the blocker-release backstop.
            builder.RegisterEntryPoint<Mq7HireCrewPresentationStep>(Lifetime.Scoped);

            // MQ8 guided-buy-cargo step (multi-stage, self-healing). CanRun gates on
            // MainQuestNos.BuyCargo + SceneKey.Port. Fires after MQ8's start dialogue closes; funnels
            // 교역소 → 아이템 구매 → ×10/구매(확정) → 교역소 닫기 → quest section (claim) by live
            // (bought, marketOpen, qtyOpen) state. Its Dispose is the blocker-release backstop.
            builder.RegisterEntryPoint<Mq8BuyCargoPresentationStep>(Lifetime.Scoped);

            // MQ9 guided-harbor step (출항소 → Ocean). CanRun gates on MainQuestNos.FastTravelMq9 +
            // SceneKey.Port. Single-stage: highlights the 출항소 button so the player sails to Ocean,
            // where the 귀항 chain (Mq9ReturnHomePresentationStep) continues. Its Dispose is the
            // blocker-release backstop.
            builder.RegisterEntryPoint<Mq9HarborPresentationStep>(Lifetime.Scoped);
        }
    }
}
