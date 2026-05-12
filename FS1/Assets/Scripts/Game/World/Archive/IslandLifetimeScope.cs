using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Game.World.Coords;
using VContainer;
using VContainer.Unity;

#pragma warning disable 618
namespace FS1.Game.World.Archive
{
    /// <summary>
    /// Child LifetimeScope for IslandScene. Inherits ProjectLifetimeScope
    /// (Stores, Application State/Services, Persistent UI). Registers
    /// IslandScene-only components so they can [Inject] state from the parent scope.
    /// </summary>
    [System.Obsolete("TopDown LifetimeScope is archived (kept bare-named to preserve IslandScene MonoScript reference) - do not extend.", error: false)]
    public sealed class IslandLifetimeScope : LifetimeScope
    {
        protected override void Configure(IContainerBuilder builder)
        {
            builder.RegisterComponentInHierarchy<GameplayInputBinder>();
            builder.RegisterComponentInHierarchy<FacilitySpawnerTopDown>();
            builder.RegisterComponentInHierarchy<FacilityEditController>();
        }
    }
}
#pragma warning restore 618
