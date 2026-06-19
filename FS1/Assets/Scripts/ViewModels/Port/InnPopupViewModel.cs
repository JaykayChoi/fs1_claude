using FS1.Core.Base;

namespace FS1.ViewModels.Port
{
    // Inn popup is a static placeholder layout (reproducing Inn Popup.dc.html) — no
    // dynamic data flows through the ViewModel yet. The class exists so InnPopupView
    // is wired through the standard View → ViewModel layering (CLIENT_RULE §3)
    // without skipping a layer, even though the body is empty for now.
    //
    // When card data (intimacy, gold, hire-success math) becomes real, add
    // ReactiveProperty fields here driven by Stores / Services rather than
    // re-introducing a View↔Store shortcut.
    public sealed class InnPopupViewModel : ViewModelBase
    {
        public InnPopupViewModel()
        {
        }
    }
}
