using FS1.Cms;

namespace FS1.Models.Application
{
    public interface IBottomTrayService
    {
        void OpenBuild();
        void OpenPortList();
        void Close();

        // Hide the tray WITHOUT clearing its selected build category — used by facility-edit
        // hide/restore (HomesteadHud) so the pre-edit category/scroll/tier can be restored on exit.
        // Distinct from Close(), which resets SelectedBuildCategory to None for the guided tutorial.
        void HidePreservingState();

        // Mirrors the Build-mode category-tab selection into BottomTrayState (None = storage
        // tab / no selection). Called from the View chain (BottomTraySection → MainViewModel)
        // on every tab commit; the guided tutorial awaits the resulting reactive value.
        void SetSelectedBuildCategory(EConstructCategory category);
    }
}
