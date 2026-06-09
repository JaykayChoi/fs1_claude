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

        // GameConfig 자체는 ProjectLifetimeScope 에서 IHomesteadMapConfig 등 5개 인터페이스로
        // 등록된다. 여기서는 별도 SerializeField 가 필요 없음 — OwnedAreaService 는 ctor 로
        // IHomesteadMapConfig 를 받아간다.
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
            // IDisposable: 씬 언로드 시 OnHomesteadSceneExited() 로 homesteadReady 래치 리셋.
            builder.RegisterEntryPoint<HomesteadQuestEntryPoint>(Lifetime.Scoped);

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
                resolver.Resolve<PlayerController>().BeginLoad();
                resolver.Resolve<HomesteadFenceBinder>().BeginLoad();
                resolver.Resolve<HomesteadShipArrivalBinder>().BeginReadiness();
            });
        }
    }
}
