using FS1.ViewModels.Login;
using FS1.Views.Login;
using VContainer;
using VContainer.Unity;

namespace FS1.Core.DI
{
    public sealed class LoginLifetimeScope : LifetimeScope
    {
        protected override void Configure(IContainerBuilder builder)
        {
            builder.RegisterComponentInHierarchy<LoginView>();
            builder.Register<LoginViewModel>(Lifetime.Scoped);
        }
    }
}
