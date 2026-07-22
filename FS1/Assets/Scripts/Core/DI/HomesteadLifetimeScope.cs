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
            // resolver) for MQ1's farm build. A single INDEPENDENT instance (its own isRunning, its
            // own per-quest blockerKey built from the No, gating on its quest No). The build-category
            // tab is CMS-derived per target facility (MQ1 farm 101 → PrimarySite). Same
            // self-register/unregister contract as the fleet-arrival step; Dispose is the scene-unload
            // blocker-release backstop. Later PlaceFacility quests (창고 MQ3, 제분소 MQ4, …) are guided
            // by the data-driven MainQuestGuide system via their CMS GuideType, not by an additional
            // hardcoded step here.
            builder.RegisterEntryPoint<MqPlaceFacilityPresentationStep>(Lifetime.Scoped)
                .WithParameter(new GuidedBuildQuest(MainQuestNos.FleetArrival));

            // MQ2 guided-produce tutorial (same AfterStartDialogue trigger + self-healing
            // contract). CanRun gates on MainQuestNos.FirstProduction, so the pipeline
            // auto-selects it over the MQ1 step — no manual ordering needed.
            builder.RegisterEntryPoint<Mq2GuidedProducePresentationStep>(Lifetime.Scoped);

            // MQ5 guided-sail tutorial — HOMESTEAD HALF (same AfterStartDialogue + self-healing
            // contract). CanRun gates on MainQuestNos.SailToPort + SceneKey.Homestead. Highlights
            // the sail/ocean button; ends when the player sails (scene exit cancels the cts). The
            // Ocean half (Mq5PortSelectPresentationStep) is registered in OceanLifetimeScope.
            builder.RegisterEntryPoint<Mq5SailPresentationStep>(Lifetime.Scoped);

            // Homestead login-recovery step for the FOREIGN-PORT quests (MQ6 여관 입장 + MQ7 동료 고용 +
            // MQ8 목재 구매, same AfterStartDialogue + single-stage contract). CanRun gates on Homestead +
            // MainQuestNos.IsForeignPortQuest. If such a quest is active while in Homestead (relogin
            // lands here, or the player walked back), highlights the ocean button — which routes straight
            // to PortScene because the fleet is parked at the foreign port — and ends on scene exit. The
            // Port halves (Mq6EnterInn / Mq7HireCrew / Mq8BuyCargo) are in PortLifetimeScope.
            builder.RegisterEntryPoint<ForeignPortReturnPresentationStep>(Lifetime.Scoped);

            // MQ9 (정착지로 이동) Homestead step. CanRun gates on Homestead + MainQuestNos.FastTravelMq9.
            // Two-state: if the fleet has arrived at port 1 (quest Completable) → highlight the quest
            // section to claim the reward; otherwise (relogin while not yet home) → highlight the ocean
            // button to head back out and 귀항. The Ocean half (Mq9ReturnHomePresentationStep) is in
            // OceanLifetimeScope, the Port half (Mq9HarborPresentationStep) in PortLifetimeScope.
            builder.RegisterEntryPoint<FS1.Game.World.Homestead.Mq9HomeReturnPresentationStep>(Lifetime.Scoped);

            builder.Register<BuildPlacementState>(Lifetime.Scoped)
                .As<IReadOnlyBuildPlacementState>()
                .As<IBuildPlacementState>()
                .AsSelf();
            builder.Register<BuildPlacementService>(Lifetime.Scoped)
                .As<IBuildPlacementService>()
                .AsSelf();

            builder.RegisterBuildCallback(resolver =>
            {
                // Read the friend-visit state (project/parent registration) at build time so this
                // callback can build the scene in visitor mode WITHOUT changing the container shape
                // (Option A: one DI graph, runtime guards — keeps RunBootDiSmoke meaningful).
                // IsVisiting only changes across a scene reload, so reading it once here is correct.
                IReadOnlyFriendVisitState friendVisit = resolver.Resolve<IReadOnlyFriendVisitState>();
                bool visiting = friendVisit != null && friendVisit.IsVisiting;

                // The gated visual loaders register their pending readiness tokens SYNCHRONOUSLY
                // here, in the build-callback window — before the coordinator begins awaiting the
                // gate. This closes the registration-window race (revealing before loaders are
                // ready → pop-in). FacilitySpawner (visitor-aware: it renders the friend's
                // facilities or the own store) and HomesteadFenceBinder register tokens that MUST
                // complete in BOTH modes, or the gate hangs and the cover never lifts.
                resolver.Resolve<FacilitySpawner>().SpawnAll();
                // 캐릭터(Mari) 스폰은 차후 결정 — 기본 비활성으로 둔다 (both modes; registers no readiness
                // token). VISITOR READ-ONLY: it must never be re-enabled while visiting — no own-player
                // character in a friend's homestead. dev 콘솔 "showmari" 로만 토글(own mode).
                resolver.Resolve<PlayerController>().gameObject.SetActive(false);
                resolver.Resolve<HomesteadFenceBinder>().BeginLoad();

                if (visiting)
                {
                    // HARD READINESS INVARIANT (visitor mode): do NOT call BeginReadiness() on the ship
                    // binder or the MQ1 cinematic runner. Their tokens are released later by systems
                    // that are SUPPRESSED while visiting (HomesteadShipArrivalBinder.Update, and the
                    // cinematic runner via HomesteadMq1CinematicReadinessEntryPoint) — registering a
                    // token with no releaser would hang the SceneReadinessGate forever and the cover
                    // would never lift. FacilitySpawner + HomesteadFenceBinder above are the ONLY
                    // readiness tokens in visitor mode.
                    //
                    // With PlayerController disabled there is no follow target, so point the free camera
                    // at the friend's owned-area centre — the visitor opens looking at the homestead and
                    // can still pan/zoom (view-only). READ-ONLY: this writes only the camera transform.
                    IOwnedAreaService visitorOwnedArea = resolver.Resolve<IOwnedAreaService>();
                    IGridCoordinateService visitorGrid = resolver.Resolve<IGridCoordinateService>();
                    BoundsInt visitorOwned = visitorOwnedArea.CurrentBounds;
                    Vector3Int visitorCenterCell = new Vector3Int(
                        visitorOwned.xMin + visitorOwned.size.x / 2,
                        visitorOwned.yMin + visitorOwned.size.y / 2,
                        0);
                    resolver.Resolve<CameraFollow>().SetVisitorNeutralAnchor(
                        visitorGrid.CellToCenterWorld(visitorCenterCell));
                }
                else
                {
                    // OWN-player build. HomesteadShipArrivalBinder.BeginReadiness only registers the
                    // token — released later in the binder's Update once the dock (spawned by
                    // FacilitySpawner) resolves and its docked/empty state is applied, so the ship
                    // reveals in its situation-correct state.
                    resolver.Resolve<HomesteadShipArrivalBinder>().BeginReadiness();
                    // 5th readiness token, registered AFTER the ship token (so the dock resolves
                    // first) but in the SAME synchronous build-callback window. Released in the
                    // runner's PrepareBeforeRevealAsync (every path) / Dispose.
                    resolver.Resolve<HomesteadMq1ArrivalCinematicRunner>().BeginReadiness();
                }
            });
        }
    }
}
