using FS1.Game.Ocean;
using VContainer;
using VContainer.Unity;

public class OceanLifetimeScope : LifetimeScope
{
    protected override void Configure(IContainerBuilder builder)
    {
        builder.RegisterComponentInHierarchy<OceanSceneManager>();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // ConsoleCommand is the same prefab/instance used in HomesteadScene.
        // It depends on ILobbyClient (cheat commands) and reaches into the
        // active OceanSceneManager via FindFirstObjectByType for ocean-only
        // toggles like `unlockmove`. Registering here ensures [Inject] runs.
        builder.RegisterComponentInHierarchy<FS1.Game.DebugTools.ConsoleCommand>();
#endif
    }
}
