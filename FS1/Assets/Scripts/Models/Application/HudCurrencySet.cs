using System;

namespace FS1.Models.Application
{
    // Bitmask of which TopBar currency pills should be visible for the
    // currently-active HUD overlay (or the default Main HUD when the overlay
    // stack is empty).
    //
    // Lives on the overlay-state entry alongside the title + close callback —
    // i.e. the HUD that pushes the entry declares its currency requirements
    // at the same time it claims the top-bar title. TopBarView reads the
    // aggregated value through IReadOnlyHudOverlayState.CurrentCurrencies and
    // toggles per-pill visibility; it never inspects which feature is on top.
    //
    // Adding a new currency means:
    //   1. Add a flag here (next power of two).
    //   2. Add a pill element to top-bar.uxml and a query/toggle in TopBarView.
    //   3. Update each HUD's Push call if it should show the new currency.
    // Bit assignment is intentionally stable (not "the last enum value + 1")
    // so saved data, network payloads, or editor inspectors that ever
    // serialize this set stay forward/backward compatible.
    [Flags]
    public enum HudCurrencySet
    {
        None = 0,

        Gold = 1 << 0,
        Gem = 1 << 1,
        Crew = 1 << 2,
        // Storage — the 4th top-bar cell (used/total Goods capacity). Now
        // flag-gated like the other pills: Homestead shows it, Ocean hides it.
        // The pill element (top-bar__pill--storage) is registered in
        // TopBarView.pills; the over-capacity red modifier on the inner label
        // is independent of this visibility flag.
        Storage = 1 << 3,

        // Convenience composites — kept here so call sites read declaratively
        // ("the overlay HUDs show the minimal trade set") instead of OR-ing
        // raw flags at every push site.
        GoldAndGem = Gold | Gem,
        GoldGemStorage = Gold | Gem | Storage,
        All = Gold | Gem | Crew | Storage,
    }
}
