using FS1.Core.Base;

namespace FS1.ViewModels.Port
{
    // Inn HUD is currently a static layout reproducing inn.html — no dynamic
    // data flows through the ViewModel yet. The class exists so the View can
    // be wired through the standard View → ViewModel layering (CLIENT_RULE §3)
    // without skipping a layer, even though the body is empty for now.
    //
    // When card data (intimacy, gold, hire-success math) becomes real, add
    // ReactiveProperty fields here driven by Stores / Services rather than
    // re-introducing a View↔Store shortcut.
    public sealed class InnHudViewModel : ViewModelBase
    {
        public InnHudViewModel()
        {
        }
    }
}
