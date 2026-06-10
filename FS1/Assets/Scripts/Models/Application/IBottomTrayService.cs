using FS1.Cms;

namespace FS1.Models.Application
{
    public interface IBottomTrayService
    {
        void OpenBuild();
        void OpenPortList();
        void Close();

        // Mirrors the Build-mode category-tab selection into BottomTrayState (None = storage
        // tab / no selection). Called from the View chain (BottomTraySection → MainViewModel)
        // on every tab commit; the guided tutorial awaits the resulting reactive value.
        void SetSelectedBuildCategory(EConstructCategory category);
    }
}
