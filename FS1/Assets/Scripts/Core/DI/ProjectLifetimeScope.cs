using FS1.Core;
using FS1.Models;
using FS1.Network;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace FS1.Core.DI
{
    public class ProjectLifetimeScope : LifetimeScope
    {
        // ProjectLifetimeScope lives in BootstrapScene but owns stores
        // (AccountStore, ItemStore, FacilityStore) that must survive scene
        // transitions. Without DontDestroyOnLoad, the scope is destroyed when
        // BootstrapScene unloads (SingleMode LoadScene), disposing the container
        // and losing the store instances. Downstream scenes (MainScene) then
        // fail to resolve these stores via fallback lookup.
        protected override void Awake()
        {
            base.Awake();
            DontDestroyOnLoad(gameObject);
        }

        protected override void Configure(IContainerBuilder builder)
        {
            // ClientNetwork remains a MonoBehaviour singleton — register the instance
            builder.RegisterComponent(ClientNetwork.Instance);

            // AccountStore is now a plain C# class — VContainer owns its lifetime
            builder.Register<AccountStore>(Lifetime.Singleton);

            // ItemStore stores inventory data received from server
            builder.Register<ItemStore>(Lifetime.Singleton);

            // FacilityStore stores per-user facility data received from server
            builder.Register<FacilityStore>(Lifetime.Singleton);

            // CrewStore stores per-user crew data received from server
            builder.Register<CrewStore>(Lifetime.Singleton);

            // Inject into BootstrapController (found in this scene's hierarchy)
            builder.RegisterComponentInHierarchy<BootstrapController>();

            // Eagerly instantiate stores at container build time so their
            // ClientNetwork event subscriptions are active BEFORE login.
            // Without this, VContainer's Singleton lifetime is lazy and the
            // stores are only created when first resolved (e.g. FacilitySpawner
            // in MainScene), by which time ItemStatus/FacilityStatus packets
            // have already been published to zero subscribers and lost.
            builder.RegisterBuildCallback(resolver =>
            {
                resolver.Resolve<AccountStore>();
                resolver.Resolve<ItemStore>();
                resolver.Resolve<FacilityStore>();
                resolver.Resolve<CrewStore>();
            });
        }
    }
}
