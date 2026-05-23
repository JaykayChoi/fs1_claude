using UnityEngine;
using UnityEngine.Tilemaps;
using FS1.Game.Camera;
using FS1.Game.Player;
using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Game.World.Coords;
using FS1.Models.Application;
using FS1.Views.World;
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
            builder.RegisterComponentInHierarchy<ObjectSpawner>();
            builder.RegisterComponentInHierarchy<PlacementInputBinder>();
            builder.RegisterComponentInHierarchy<TilemapRendererValidator>();
            builder.RegisterComponentInHierarchy<FacilityEditController>();
            builder.RegisterComponentInHierarchy<FacilityEditTileOverlay>();
            builder.RegisterComponentInHierarchy<FacilityEditCircularUI>();
            builder.RegisterComponentInHierarchy<GameplayInputBinder>();
            builder.RegisterComponentInHierarchy<HomesteadFenceBinder>();
            builder.RegisterComponentInHierarchy<HomesteadCloudOverlayController>();
            builder.RegisterComponentInHierarchy<PlayerController>();
            // ConsoleCommand was previously RegisterComponentInHierarchy'd
            // here; it has been elevated to a Persistent HUD prefab owned by
            // ProjectLifetimeScope (RegisterDebugConsole) so the debug console
            // works in every scene including Login / Bootstrap. Do not
            // re-register in scene scopes — that would double-instantiate.

            builder.Register<BuildPlacementState>(Lifetime.Scoped)
                .As<IReadOnlyBuildPlacementState>()
                .As<IBuildPlacementState>()
                .AsSelf();
            builder.Register<BuildPlacementService>(Lifetime.Scoped)
                .As<IBuildPlacementService>()
                .AsSelf();

            builder.RegisterBuildCallback(resolver =>
            {
                // Homestead's bright daytime palette clashes with the default
                // Dark HUD chrome. Flip to Light so Profile/Quest/Chat/TopBar
                // use the warm parchment palette. Reverts to Dark automatically
                // when the player leaves Homestead (OceanLifetimeScope does
                // nothing → default Dark kicks in on next resolve cycle, or
                // the scene-specific scope rebuild resets it).
                resolver.Resolve<IHudThemeState>().SetTheme(HudTheme.Light);
                resolver.Resolve<FacilitySpawner>().SpawnAll();
                resolver.Resolve<ObjectSpawner>().SpawnAll();
            });
        }
    }
}
