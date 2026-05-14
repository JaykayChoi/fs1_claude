using FS1.Core.Base;

namespace FS1.Models.Application
{
    public interface IReadOnlyBottomTrayState
    {
        IReadOnlyReactiveProperty<bool> IsOpen { get; }
        IReadOnlyReactiveProperty<BottomTrayMode> Mode { get; }
    }

    public interface IBottomTrayState : IReadOnlyBottomTrayState
    {
        void SetOpen(bool value);
        void SetMode(BottomTrayMode mode);
    }

    public sealed class BottomTrayState : IBottomTrayState
    {
        private readonly ReactiveProperty<bool> isOpen = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<BottomTrayMode> mode = new ReactiveProperty<BottomTrayMode>(BottomTrayMode.Build);

        public IReadOnlyReactiveProperty<bool> IsOpen => isOpen;
        public IReadOnlyReactiveProperty<BottomTrayMode> Mode => mode;

        public void SetOpen(bool value)
        {
            isOpen.Value = value;
        }

        public void SetMode(BottomTrayMode value)
        {
            mode.Value = value;
        }
    }
}
