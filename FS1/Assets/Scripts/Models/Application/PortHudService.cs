using FS1.Cms;
using FS1.Core.Navigation;
using FS1.Views.Port;
using VContainer;

namespace FS1.Models.Application
{
    public sealed class PortHudService : IPortHudService
    {
        private readonly IPortHudState state;
        private readonly HudManager hudManager;

        // Resolve PortHudView lazily via IObjectResolver. This breaks the
        // apparent View↔Service cycle without requiring a View→Service Bind
        // callback (see plan R3 / R7). Eager Container.Resolve<PortHudView>()
        // happens in ProjectLifetimeScope.OnSceneLoaded, so by the time Open()
        // calls resolver.Resolve<PortHudView>() the View's Awake/Start have
        // already run and `root` is cached.
        //
        // (We use IObjectResolver rather than Func<PortHudView> because this
        // VContainer version does not auto-generate an implicit Func<T> factory
        // for arbitrary registered types — see VContainerException
        // "No such registration of type: System.Func`1[FS1.Views.Port.PortHudView]".)
        private readonly IObjectResolver resolver;

        public PortHudService(IPortHudState state, HudManager hudManager, IObjectResolver resolver)
        {
            this.state = state;
            this.hudManager = hudManager;
            this.resolver = resolver;
        }

        public void Open(CmsPortRow port)
        {
            if (port == null)
            {
                return;
            }

            // Double-open idempotency: if PortHud is already active, only refresh
            // the port name. Pushing the same view onto its own history would
            // corrupt the back stack so that one Close() leaves it visible.
            state.SetPortName(port.Name);
            if (state.IsActive.Value)
            {
                return;
            }

            // Order matters: set IsActive FIRST so TopBar's port-center + close
            // button overlays render within the same frame the HUD appears;
            // THEN ask HudManager to push the view. Reversing the order would
            // produce a one-frame flash where PortHudView is visible but the
            // top-bar still shows the resource-only layout. This is the
            // symmetric counterpart of Close()'s state→hud ordering below.
            state.SetActive(true);
            hudManager.NavigateTo(resolver.Resolve<PortHudView>());
        }

        public void Close()
        {
            if (!state.IsActive.Value)
            {
                return;
            }

            // Order matters: clear IsActive FIRST so TopBar's overlay groups hide
            // synchronously within this frame; THEN ask HudManager to pop back to
            // the previous HudView. Reversing the order would leave the port name
            // visible during the transition frame.
            state.SetActive(false);
            hudManager.GoBack();
        }
    }
}
