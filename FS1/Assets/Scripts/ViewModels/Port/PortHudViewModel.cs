using FS1.Core.Base;
using FS1.Models.Application;

namespace FS1.ViewModels.Port
{
    // Pure delegation to IReadOnlyPortHudState. The View binds to this property
    // rather than to the state directly so we keep the View → ViewModel →
    // Application State layering intact (CLIENT_RULE.md §3).
    public sealed class PortHudViewModel : ViewModelBase
    {
        public IReadOnlyReactiveProperty<string> PortName { get; }

        public PortHudViewModel(IReadOnlyPortHudState state)
        {
            PortName = state.PortName;
        }
    }
}
