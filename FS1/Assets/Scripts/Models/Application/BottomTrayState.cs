using FS1.Cms;
using FS1.Core.Base;

namespace FS1.Models.Application
{
    public interface IReadOnlyBottomTrayState
    {
        IReadOnlyReactiveProperty<bool> IsOpen { get; }
        IReadOnlyReactiveProperty<BottomTrayMode> Mode { get; }

        // Currently-selected BUILD-mode category tab. None = the storage sentinel tab or no
        // selection (tray closed / PortList mode). Promoted from BottomTraySection-local state
        // to App State so the MQ1 guided-build tutorial can await "기초자원 tab selected"
        // reactively (CLIENT_RULE §13) — the section remains the single writer, via
        // IBottomTrayService.
        IReadOnlyReactiveProperty<EConstructCategory> SelectedBuildCategory { get; }
    }

    public interface IBottomTrayState : IReadOnlyBottomTrayState
    {
        void SetOpen(bool value);
        void SetMode(BottomTrayMode mode);
        void SetSelectedBuildCategory(EConstructCategory category);
    }

    public sealed class BottomTrayState : IBottomTrayState
    {
        private readonly ReactiveProperty<bool> isOpen = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<BottomTrayMode> mode = new ReactiveProperty<BottomTrayMode>(BottomTrayMode.Build);
        private readonly ReactiveProperty<EConstructCategory> selectedBuildCategory =
            new ReactiveProperty<EConstructCategory>(EConstructCategory.None);

        public IReadOnlyReactiveProperty<bool> IsOpen => isOpen;
        public IReadOnlyReactiveProperty<BottomTrayMode> Mode => mode;
        public IReadOnlyReactiveProperty<EConstructCategory> SelectedBuildCategory => selectedBuildCategory;

        public void SetOpen(bool value)
        {
            isOpen.Value = value;
        }

        public void SetMode(BottomTrayMode value)
        {
            mode.Value = value;
        }

        public void SetSelectedBuildCategory(EConstructCategory category)
        {
            selectedBuildCategory.Value = category;
        }
    }
}
