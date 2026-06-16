using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using FS1.Core.Popup;
using FS1.ViewModels.Main;
using VContainer;
using VContainer.Unity;

namespace FS1.Core.Navigation
{
    // The single ESC / back-button driver for the whole gameplay HUD, migrated from
    // MainView.Update. Exactly one instance exists regardless of scene (registered as a
    // VContainer ITickable entry point), so the back chain runs once — HUDs do NOT each poll
    // the keyboard. Replaces the per-MainView ESC Update loop that the scene-default HUDs
    // (HomesteadHud / OceanHud) deliberately do not carry.
    //
    // Resolver-only injection (same pattern as PersistentHudCoordinator): this is an EAGER
    // entry point, so injecting the concrete PopupManager / HudManager prefab components and
    // MainViewModel directly would force them to instantiate at container build — over
    // Bootstrap/Login, defeating the coordinator's lazy-HUD deferral. Instead they are resolved
    // lazily, only on the first ESC press in a gameplay scene (by which point the coordinator
    // has already created them, so Resolve returns the existing instances).
    //
    // DI_GUIDE §7: no ctor side effects — the ctor only stores the resolver; all logic lives in
    // Tick(). It polls Keyboard.current itself (a pure-C# IInitializable like the coordinator
    // cannot, which is why this is a separate ITickable).
    public sealed class HudInputDriver : ITickable
    {
        private readonly IObjectResolver resolver;

        private PopupManager popupManager;
        private HudManager hudManager;
        private MainViewModel viewModel;

        public HudInputDriver(IObjectResolver resolver)
        {
            this.resolver = resolver;
        }

        public void Tick()
        {
            if (Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                return;
            }

            // ESC only drives the HUD in gameplay scenes. Gating here keeps the back chain inert
            // on Bootstrap/Login (no HUD exists there) and avoids resolving — hence creating —
            // the persistent HUD managers before the first gameplay scene. PortScene is included:
            // it is a gameplay scene whose root HUD is the Port HUD, and Inn/Market overlays open
            // on top of it and must be ESC-closable. When no overlay is up, PortHudView's
            // OnBackRequested consumes ESC as a no-op (PortScene has no return target yet).
            string scene = SceneManager.GetActiveScene().name;
            if (scene != SceneNames.Homestead
                && scene != SceneNames.Ocean
                && scene != SceneNames.Port)
            {
                return;
            }

            if (popupManager == null)
            {
                popupManager = resolver.Resolve<PopupManager>();
            }
            if (hudManager == null)
            {
                hudManager = resolver.Resolve<HudManager>();
            }
            if (viewModel == null)
            {
                viewModel = resolver.Resolve<MainViewModel>();
            }

            // Aggregated shortcut lock (multi-key: dialogue open, build placement, MQ1 cinematic):
            // the WHOLE ESC/back-button chain is inert — including popup-close, which is itself a
            // shortcut. Flows that need their own ESC handling while this is set (e.g. placement
            // cancel) read the keyboard at the scene level, not through this chain.
            if (viewModel.IsShortcutBlocked.Value)
            {
                return;
            }

            if (popupManager.HandleBackButton())
            {
                return;
            }

            if (hudManager.HandleBackButton())
            {
                return;
            }

            viewModel.ToggleMenu();
        }
    }
}
