using FS1.Game.Island;
using FS1.Game.World;
using VContainer;
using VContainer.Unity;

namespace FS1.Core.DI
{
    /// <summary>
    /// Child LifetimeScope for IslandScene. Inherits ProjectLifetimeScope
    /// (Stores, Application State/Services, Persistent UI). Registers
    /// IslandScene-only components so they can [Inject] state from the parent scope.
    /// </summary>
    public sealed class IslandLifetimeScope : LifetimeScope
    {
        protected override void Configure(IContainerBuilder builder)
        {
            builder.RegisterComponentInHierarchy<GameplayInputBinder>();
            builder.RegisterComponentInHierarchy<FacilitySpawner>();
            builder.RegisterComponentInHierarchy<FacilityEditController>();
        }
    }
}
