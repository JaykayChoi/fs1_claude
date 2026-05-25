using FS1.Core.Base;

namespace FS1.Models.Application
{
    // Slim 1-file pattern (CLIENT_RULE §3): single ReactiveProperty IsActive
    // with trivial mutation. The displayed TopBar title is a fixed localized
    // string ("교역소" / "Trade") owned by MarketHudService, not by state.

    public interface IReadOnlyMarketHudState
    {
        IReadOnlyReactiveProperty<bool> IsActive { get; }
    }

    public interface IMarketHudState : IReadOnlyMarketHudState
    {
        void SetActive(bool value);
    }

    public sealed class MarketHudState : IMarketHudState
    {
        private readonly ReactiveProperty<bool> isActive = new ReactiveProperty<bool>(false);

        public IReadOnlyReactiveProperty<bool> IsActive => isActive;

        public void SetActive(bool value) => isActive.Value = value;
    }
}
