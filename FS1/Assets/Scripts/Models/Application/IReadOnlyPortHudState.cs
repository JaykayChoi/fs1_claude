using FS1.Cms;
using FS1.Core.Base;

namespace FS1.Models.Application
{
    // Read-only view consumed by HudChromeView (to toggle the port-center / close-row
    // overlay groups, folded in from the former TopBar) and PortHudViewModel (to surface
    // the current port name).
    // ViewModels and Views depend on this interface, not on the writable IPortHudState
    // or the concrete PortHudState — per CLIENT_RULE.md §3.
    public interface IReadOnlyPortHudState
    {
        IReadOnlyReactiveProperty<string> PortName { get; }
        IReadOnlyReactiveProperty<bool> IsActive { get; }

        // The CmsPortRow for the currently open port. Null when no port HUD
        // is active. Used by MarketPopupViewModel to read the active port (its
        // PortNo drives the trade port_status / cms.Market lookups) without
        // threading the port through every Open() call.
        CmsPortRow CurrentPort { get; }
    }
}
