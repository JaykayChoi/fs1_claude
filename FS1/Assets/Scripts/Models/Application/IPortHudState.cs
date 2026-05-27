using FS1.Cms;

namespace FS1.Models.Application
{
    // Writable interface — only IPortHudService should depend on this. Keeping
    // mutation methods off IReadOnlyPortHudState prevents Views/ViewModels from
    // accidentally flipping HUD activation state outside the Service.
    public interface IPortHudState : IReadOnlyPortHudState
    {
        void SetPortName(string value);
        void SetActive(bool value);
        void SetCurrentPort(CmsPortRow port);
    }
}
