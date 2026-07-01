using UnityEngine;
using UnityEngine.Tilemaps;
using FS1.Game.Camera;
using FS1.Game.Player;
using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Game.World.Coords;
using FS1.Models.Application;
using VContainer;
using VContainer.Unity;

namespace FS1.Core.DI
{
    /// <summary>
    /// Child LifetimeScope for HomesteadScene (QuarterView active scene).
    /// Inherits ProjectLifetimeScope (Stores, Application State/Services,
    /// Persistent UI). Registers scene-scoped IGridCoordinateService bound to
    /// the in-scene Grid plus the QV scene binders. parentReference.TypeName
    /// must equal "FS1.Core.DI.ProjectLifetimeScope".
    /// </summary>
    public sealed class HomesteadLifetimeScope : LifetimeScope
    {
        [Header("Scene Refs")]
        [SerializeField] private Grid sceneGrid;

        [Header("Passability blocker")]
        [Tooltip("Tile asset placed on the collider tilemap to block a cell.")]
        [SerializeField] private TileBase blockerTile;

        [Header("MQ1 cinematic skip overlay")]
        [Tooltip("Skip-button overlay prefab (own UIDocument) for the MQ1 fleet-arrival cinematic. "
            + "Registered scene-scoped WITHOUT DontDestroyOnLoad so it is destroyed on scene unload "
            + "(no Home→Ocean leak).")]
        [SerializeField] private FS1.Views.Cinematic.CinematicSkipOverlayView cinematicSkipOverlayPrefab;

        // HomesteadConfig 는 ProjectLifetimeScope 에서 IHomesteadMapConfig /
        // IHomesteadShipArrivalConfig 인터페이스로 등록된다. 여기서는 별도 SerializeField 가
        // 필요 없음 — OwnedAreaService 는 ctor 로 IHomesteadMapConfig 를 받아간다.
        protected override void Configure(IContainerBuilder builder)
        {
            builder.Register<GridCoordinateService>(Lifetime.Scoped)
                .As<IGridCoordinateService>()
                .AsSelf()
                .WithParameter(_ => sceneGrid);

            builder.Register<PassabilityManager>(Lifetime.Scoped)
                .AsSelf()
                .WithParameter("blockerTile", blockerTile);

            builder.Register<OwnedAreaService>(Lifetime.Scoped)
                .As<IOwnedAreaService>()
                .AsSelf();

            // Advances the owned area after a 공관 tile expand: subscribes to
            // AccountStore.HomesteadExpansionCountChanged (raised by the L2C.ExpandTile response)
            // and calls OwnedAreaService.Refresh(), so the map grows without a relog. Pure-C#
            // entry point (Initialize/Dispose lifecycle), scene-scoped alongside OwnedAreaService.
            builder.RegisterEntryPoint<HomesteadOwnedAreaBinder>(Lifetime.Scoped);

            builder.RegisterComponentInHierarchy<TilemapBuilder>();
            builder.RegisterComponentInHierarchy<CameraFollow>();
            builder.RegisterComponentInHierarchy<CameraZoomBoundsBinder>();
            builder.RegisterComponentInHierarchy<FacilitySpawner>();
            builder.RegisterComponentInHierarchy<PlacementInputBinder>();
            builder.RegisterComponentInHierarchy<TilemapRendererValidator>();
            builder.RegisterComponentInHierarchy<FacilityEditController>();
            builder.RegisterComponentInHierarchy<FacilityEditTileOverlay>();
            // FacilityEditActionBar (the screen-space edit UI) needs no DI — it is a plain
            // MonoBehaviour referenced by FacilityEditController via SerializeField.
            builder.RegisterComponentInHierarchy<GameplayInputBinder>();
            builder.RegisterComponentInHierarchy<HomesteadFenceBinder>();
            builder.RegisterComponentInHierarchy<HomesteadCloudOverlayController>();
            builder.RegisterComponentInHierarchy<HomesteadShipArrivalBinder>();
            builder.RegisterComponentInHierarchy<PlayerController>();
#if FS1_INCLUDE_LOCALBACKEND
            builder.RegisterComponentInHierarchy<FS1.Game.HomesteadSceneEntryGuard>();
#endif
            // ConsoleCommand was previously RegisterComponentInHierarchy'd
            // here; it has been elevated to a Persistent HUD prefab owned by
            // ProjectLifetimeScope (RegisterDebugConsole) so the debug console
            // works in every scene including Login / Bootstrap. Do not
            // re-register in scene scopes — that would double-instantiate.

            // 씬 준비 완료 후 메인 퀘스트 ready 체크를 발화하는 진입점.
            // IAsyncStartable: SceneReadinessGate 완료 후 MainQuestFlowService.OnHomesteadSceneReady() 호출.
            // IDisposable: 씬 언로드 시 OnHomesteadSceneExited() 로 activeSceneKey 래치(Homestead) 리셋.
            builder.RegisterEntryPoint<HomesteadQuestEntryPoint>(Lifetime.Scoped);

            // 함대 도착 커밋터. 홈스테드 씬에서만 살아있어(씬-스코프) Ocean 의 HandleShipArrived 와
            // 이중 arrive 가 구조적으로 불가능. 단일 함대의 현재 leg 가 도착(now >= eta)하면
            // /fleet/arrive 를 선제 호출해 Pos==Target 을 커밋, 홈스테드에서도 stationary 판정(창고
            // 선창 등)이 정확해진다. 자세한 동작은 HomesteadArrivalCommitter 클래스 헤더 주석 참조.
            builder.RegisterEntryPoint<HomesteadArrivalCommitter>(Lifetime.Scoped);

            // MQ1 fleet-arrival cinematic (tutorial presentation). The runner is the scene-scoped
            // orchestrator (AsSelf — resolved by the entry points + the build-callback); the
            // readiness entry point runs PrepareBeforeRevealAsync pre-reveal; the step self-registers
            // to the Singleton QuestPresentationPipeline on Initialize and unregisters on Dispose.
            // AsSelf — resolved by the entry points + the build-callback. The runner is IDisposable
            // and its Dispose() (release all 6 input keys + IsActive=false + readiness token) is the
            // leak-proof scene-unload exit (driver #2): VContainer auto-disposes the resolved Scoped
            // instance on scope teardown by inspecting the concrete type, independent of the As<>
            // faces — so no explicit .As<IDisposable>() is needed, but the cleanup IS load-bearing.
            // MQ1 cinematic skip-button overlay (own UIDocument). Scene-scoped via
            // RegisterComponentInNewPrefab WITHOUT DontDestroyOnLoad — so VContainer destroys the
            // instantiated overlay GameObject when this scope tears down on scene unload (no
            // Home→Ocean leak, AC-8). The runner ctor-injects it; registered BEFORE the runner so
            // it resolves as a dependency. Skip silently if the slot is unwired (the runner
            // null-guards the overlay), so a missing prefab degrades to "no skip button", never a
            // resolve failure.
            if (cinematicSkipOverlayPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(cinematicSkipOverlayPrefab, Lifetime.Scoped)
                    .AsSelf();
            }

            builder.Register<HomesteadMq1ArrivalCinematicRunner>(Lifetime.Scoped).AsSelf();
            builder.RegisterEntryPoint<HomesteadMq1CinematicReadinessEntryPoint>(Lifetime.Scoped);
            builder.RegisterEntryPoint<Mq1FleetArrivalPresentationStep>(Lifetime.Scoped);

            // Shared guided-build tutorial (AfterStartDialogue trigger + self-healing stage
            // resolver), registered ONCE PER PlaceFacility quest. Each WithParameter produces an
            // INDEPENDENT instance (separate isRunning, separate per-quest blockerKey built from
            // the No, gating on its own quest No). The build-category tab is CMS-derived per
            // target facility, so MQ1 (farm 101 → PrimarySite) stays byte-identical while MQ8
            // (창고 30 → Infra) targets its own tab. Same self-register/unregister contract as the
            // fleet-arrival step; each Dispose is the scene-unload blocker-release backstop.
            // Future PlaceFacility tutorial = one more WithParameter line, no new class.
            builder.RegisterEntryPoint<MqPlaceFacilityPresentationStep>(Lifetime.Scoped)
                .WithParameter(new GuidedBuildQuest(MainQuestNos.FleetArrival));
            builder.RegisterEntryPoint<MqPlaceFacilityPresentationStep>(Lifetime.Scoped)
                .WithParameter(new GuidedBuildQuest(MainQuestNos.BuildStorage));

            // MQ2 guided-produce tutorial (same AfterStartDialogue trigger + self-healing
            // contract). CanRun gates on MainQuestNos.FirstProduction, so the pipeline
            // auto-selects it over the MQ1 step — no manual ordering needed.
            builder.RegisterEntryPoint<Mq2GuidedProducePresentationStep>(Lifetime.Scoped);

            // MQ3 guided-sail tutorial — HOMESTEAD HALF (same AfterStartDialogue + self-healing
            // contract). CanRun gates on MainQuestNos.SailToPort + SceneKey.Homestead. Highlights
            // the sail/ocean button; ends when the player sails (scene exit cancels the cts). The
            // Ocean half (Mq3PortSelectPresentationStep) is registered in OceanLifetimeScope.
            builder.RegisterEntryPoint<Mq3SailPresentationStep>(Lifetime.Scoped);

            // Homestead login-recovery step for the FOREIGN-PORT quests (MQ4 여관 입장 + MQ5 동료 고용 +
            // MQ6 목재 구매, same AfterStartDialogue + single-stage contract). CanRun gates on Homestead +
            // MainQuestNos.IsForeignPortQuest. If such a quest is active while in Homestead (relogin
            // lands here, or the player walked back), highlights the ocean button — which routes straight
            // to PortScene because the fleet is parked at the foreign port — and ends on scene exit. The
            // Port halves (Mq4EnterInn / Mq5HireCrew / Mq6BuyCargo) are in PortLifetimeScope.
            builder.RegisterEntryPoint<ForeignPortReturnPresentationStep>(Lifetime.Scoped);

            // MQ7 (정착지로 이동) Homestead step. CanRun gates on Homestead + MainQuestNos.FastTravelMq7.
            // Two-state: if the fleet has arrived at port 1 (quest Completable) → highlight the quest
            // section to claim the reward; otherwise (relogin while not yet home) → highlight the ocean
            // button to head back out and 귀항. The Ocean half (Mq7ReturnHomePresentationStep) is in
            // OceanLifetimeScope, the Port half (Mq7HarborPresentationStep) in PortLifetimeScope.
            builder.RegisterEntryPoint<FS1.Game.World.Homestead.Mq7HomeReturnPresentationStep>(Lifetime.Scoped);

            builder.Register<BuildPlacementState>(Lifetime.Scoped)
                .As<IReadOnlyBuildPlacementState>()
                .As<IBuildPlacementState>()
                .AsSelf();
            builder.Register<BuildPlacementService>(Lifetime.Scoped)
                .As<IBuildPlacementService>()
                .AsSelf();

            builder.RegisterBuildCallback(resolver =>
            {
                // The gated visual loaders register their pending readiness tokens SYNCHRONOUSLY
                // here, in the build-callback window — before the coordinator
                // (GameSceneService.LoadHomesteadAsync / the in-game transition) begins awaiting
                // the gate. This closes the registration-window race: if the gate started on "any
                // token pending" it could complete early (only FacilitySpawner registered) and
                // reveal before Mari / fence / dock-ship were ready → pop-in. PlayerController and
                // HomesteadFenceBinder are RegisterComponentInHierarchy above, so they resolve
                // here; their BeginLoad both registers the token and kicks the load (relocated out
                // of Start so registration is synchronous, not a frame later).
                // HomesteadShipArrivalBinder.BeginReadiness only registers the token — it is
                // released later, in the binder's Update, once the dock (spawned by
                // FacilitySpawner) is resolved and its docked/empty state is applied, so the dock
                // ship reveals in its situation-correct state.
                resolver.Resolve<FacilitySpawner>().SpawnAll();
                // 캐릭터(Mari) 스폰은 차후 결정 — 기본 비활성으로 둔다. BeginLoad(스프라이트
                // 로드 + readiness 토큰)를 호출하지 않으므로 게이트는 캐릭터를 기다리지 않는다.
                // dev 콘솔 "showmari" 커맨드로 토글 가능(켜는 시점에 BeginLoad 수행).
                // resolver.Resolve<PlayerController>().BeginLoad();
                resolver.Resolve<PlayerController>().gameObject.SetActive(false);
                resolver.Resolve<HomesteadFenceBinder>().BeginLoad();
                resolver.Resolve<HomesteadShipArrivalBinder>().BeginReadiness();
                // 5th readiness token, registered AFTER the ship token (so the dock resolves
                // first) but in the SAME synchronous build-callback window — so the gate cannot
                // complete before the cinematic is accounted for. Released in the runner's
                // PrepareBeforeRevealAsync (every path) / Dispose.
                resolver.Resolve<HomesteadMq1ArrivalCinematicRunner>().BeginReadiness();
            });
        }
    }
}
