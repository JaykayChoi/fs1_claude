using FS1.Game.Ocean;
using VContainer;
using VContainer.Unity;

public class OceanLifetimeScope : LifetimeScope
{
    protected override void Configure(IContainerBuilder builder)
    {
        builder.RegisterComponentInHierarchy<OceanSceneManager>();
    }
}
