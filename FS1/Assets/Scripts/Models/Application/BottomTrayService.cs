using FS1.Cms;

namespace FS1.Models.Application
{
    public sealed class BottomTrayService : IBottomTrayService
    {
        private const string BlockerKey = "BottomTray";

        private readonly IBottomTrayState state;
        private readonly IGameplayInputBlockState input;

        public BottomTrayService(IBottomTrayState state, IGameplayInputBlockState input)
        {
            this.state = state;
            this.input = input;
        }

        public void OpenBuild() => Open(BottomTrayMode.Build);

        public void OpenPortList() => Open(BottomTrayMode.PortList);

        private void Open(BottomTrayMode mode)
        {
            state.SetMode(mode);
            state.SetOpen(true);
            input.SetMovementBlocker(BlockerKey, true);
            input.SetCameraDragForce(BlockerKey, true);
        }

        public void Close()
        {
            state.SetOpen(false);
            // A closed tray has no selected build category — reset so the guided tutorial's
            // "기초자원 selected" wait can never be satisfied by a stale value from a previous
            // open/close cycle (the section re-fires the selection on every open anyway).
            state.SetSelectedBuildCategory(EConstructCategory.None);
            input.SetMovementBlocker(BlockerKey, false);
            input.SetCameraDragForce(BlockerKey, false);
        }

        // Hide the tray but KEEP SelectedBuildCategory intact (mirrors Close() minus the category
        // reset). Facility-edit hide/restore needs the pre-edit category preserved so the tray can
        // reopen exactly as the player left it; the category-reset in Close() exists only to keep the
        // guided tutorial's "기초자원 selected" wait from latching a stale value, which the
        // edit-restore path does not need. Both blockers are released, same as Close().
        public void HidePreservingState()
        {
            state.SetOpen(false);
            input.SetMovementBlocker(BlockerKey, false);
            input.SetCameraDragForce(BlockerKey, false);
        }

        public void SetSelectedBuildCategory(EConstructCategory category)
        {
            state.SetSelectedBuildCategory(category);
        }
    }
}
