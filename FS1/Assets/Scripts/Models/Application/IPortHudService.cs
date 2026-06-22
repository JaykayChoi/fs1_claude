using FS1.Cms;

namespace FS1.Models.Application
{
    // Single point that mutates PortHudState AND drives HudManager navigation.
    // Callers (PortPopupViewModel for Enter, HudChromeView for the close button)
    // never coordinate two state mutations themselves.
    public interface IPortHudService
    {
        void Open(CmsPortRow port);
        void Close();
    }
}
