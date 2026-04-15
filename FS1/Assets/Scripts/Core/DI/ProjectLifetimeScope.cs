using FS1.Core;
using FS1.Models;
using FS1.Network;
using VContainer;
using VContainer.Unity;

namespace FS1.Core.DI
{
    public class ProjectLifetimeScope : LifetimeScope
    {
        protected override void Configure(IContainerBuilder builder)
        {
            // ClientNetwork remains a MonoBehaviour singleton — register the instance
            builder.RegisterComponent(ClientNetwork.Instance);

            // AccountStore is now a plain C# class — VContainer owns its lifetime
            builder.Register<AccountStore>(Lifetime.Singleton);

            // ItemStore stores inventory data received from server
            builder.Register<ItemStore>(Lifetime.Singleton);

            // Inject into BootstrapController (found in this scene's hierarchy)
            builder.RegisterComponentInHierarchy<BootstrapController>();
        }
    }
}
