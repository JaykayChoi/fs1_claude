using FS1.Core.Base;

namespace FS1.Models.Application
{
    public interface IReadOnlyGameplayInputBlockState
    {
        IReadOnlyReactiveProperty<bool> IsMovementBlocked { get; }
        IReadOnlyReactiveProperty<bool> IsCameraDragForced { get; }
        IReadOnlyReactiveProperty<bool> IsShortcutBlocked { get; }
    }
}
