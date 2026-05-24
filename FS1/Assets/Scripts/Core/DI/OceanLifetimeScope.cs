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
        }
    }
}
