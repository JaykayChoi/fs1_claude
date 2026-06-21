using FS1.Game.Ocean;
using VContainer;
using VContainer.Unity;

namespace FS1.Core.DI
{
    public sealed class OceanLifetimeScope : LifetimeScope
    {
        protected override void Configure(IContainerBuilder builder)
        {
            builder.RegisterComponentInHierarchy<OceanSceneManager>();

            // ConsoleCommand was previously RegisterComponentInHierarchy'd here;
            // it has been elevated to a Persistent HUD prefab owned by
            // ProjectLifetimeScope (RegisterDebugConsole) so the debug console
            // works in every scene including Login / Bootstrap. Do not re-register
            // in scene scopes — that would double-instantiate.

            // Register the Ocean readiness pending token in the SYNCHRONOUS build-callback
            // window (mirrors HomesteadLifetimeScope:81-96, which exists precisely so
            // "registration is synchronous, not a frame later"). The callback runs AFTER
            // VContainer injection (so OceanSceneManager.gate is non-null) and BEFORE the
            // coordinator's additive LoadSceneAsync await returns — so the token exists
            // before GameSceneService awaits the gate.
            //
            // This MUST NOT be done in OceanSceneManager.Awake: the manager is
            // [DefaultExecutionOrder(-100)], so its Awake runs BEFORE this scope's
            // Awake/Build/[Inject] Construct → gate would still be null in Awake →
            // RegisterPending no-ops → the empty gate completes immediately → silent
            // pop-in on EVERY Ocean entry. The build-callback site avoids that.
            // Ocean readiness gate 완료 후 MQ3 가이드의 Ocean 절반을 재개하는 진입점
            // (HomesteadQuestEntryPoint 의 미러). IAsyncStartable: gate 완료 후
            // MainQuestFlowService.OnOceanSceneReady() 호출 → AfterStartDialogue(SceneKey.Ocean)
            // 재발화. IDisposable: 씬 언로드 시 OnOceanSceneExited() 로 in-flight Ocean 가이드 취소 +
            // cts 재생성. Build-callback 의 BeginReadiness 가 같은 동기 윈도에서 "Ocean" 토큰을 먼저
            // 등록하므로, 이 진입점의 gate await 는 토큰이 존재한 뒤 시작된다.
            builder.RegisterEntryPoint<OceanQuestEntryPoint>(Lifetime.Scoped);

            // MQ3 guided-sail tutorial — OCEAN HALF. Same AfterStartDialogue + self-healing
            // contract as the homestead steps; CanRun gates on MainQuestNos.SailToPort +
            // SceneKey.Ocean, so the pipeline only runs it on Ocean for MQ3. Funnels port-list
            // button → target-port card → 이동 button; terminal = fleet departed toward the target.
            // Its Dispose is the scene-unload blocker-release backstop.
            builder.RegisterEntryPoint<FS1.Game.Ocean.Mq3PortSelectPresentationStep>(Lifetime.Scoped);

            // MQ7 guided-return-home tutorial — OCEAN HALF. CanRun gates on MainQuestNos.FastTravelMq7 +
            // SceneKey.Ocean. Funnels 귀항 button → confirm 확인 → FleetTraveling (the SAME fast-travel
            // speed + block + Loc_TutorialFastTravel overlay MQ3 reuses); terminal = Ocean unload on
            // arrival at port 1 (→ Homestead, where Mq7HomeReturnPresentationStep claims). Its Dispose
            // is the scene-unload blocker-release backstop.
            builder.RegisterEntryPoint<FS1.Game.Ocean.Mq7ReturnHomePresentationStep>(Lifetime.Scoped);

            builder.RegisterBuildCallback(resolver =>
            {
                resolver.Resolve<OceanSceneManager>().BeginReadiness();
            });
        }
    }
}
