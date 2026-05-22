using FS1.Core.Base;

namespace FS1.Models.Application
{
    // Slim 1-file pattern (CLIENT_RULE §3): a single ReactiveProperty with
    // trivial mutation keeps the read-only interface, writable interface, and
    // sealed class in one file. Inn HUD only needs IsActive — the displayed
    // title is a fixed localized string ("여관" / "Inn") so it does not live
    // in state.

    public interface IReadOnlyInnHudState
    {
        IReadOnlyReactiveProperty<bool> IsActive { get; }
    }

    public interface IInnHudState : IReadOnlyInnHudState
    {
        void SetActive(bool value);
    }

    public sealed class InnHudState : IInnHudState
    {
        private readonly ReactiveProperty<bool> isActive = new ReactiveProperty<bool>(false);

        public IReadOnlyReactiveProperty<bool> IsActive => isActive;

        public void SetActive(bool value) => isActive.Value = value;
    }
}
