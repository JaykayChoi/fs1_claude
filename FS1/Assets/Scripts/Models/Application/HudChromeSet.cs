using System;

namespace FS1.Models.Application
{
    // Bitmask of which shared HUD "chrome" regions should be visible for the
    // currently-active HUD (or, when an overlay HUD is on top, what that
    // overlay declares — typically None). Mirrors HudCurrencySet exactly: the
    // value lives on the overlay-state entry alongside the title + currency
    // set, so the HUD that owns the stack top declares its chrome requirements
    // at the same moment. HudChromeView reads the aggregated value through
    // IReadOnlyHudOverlayState.CurrentChrome and toggles per-region .hidden; it
    // never inspects which feature is on top.
    //
    // Chrome = the elements that used to live inside MainView and are now a
    // shared persistent layer: the profile card, the quest card, the chat bar,
    // the top-right button cluster, and the 정착지 / go-home button. Each
    // base HUD (Homestead / Ocean) turns on the subset it wants; focused
    // overlay HUDs (Inn / Port / Market / Mail) declare None so all chrome
    // hides while they are on top — matching the pre-refactor behavior where
    // the whole MainView hid.
    //
    // Adding a new chrome region means:
    //   1. Add a flag here (next power of two).
    //   2. Add the element to hud-chrome.uxml and a section + query/toggle in
    //      HudChromeView.
    //   3. Update each HUD's base declaration (PushBase) if it should show it.
    // Bit assignment is intentionally stable (not "the last enum value + 1")
    // for the same forward/backward-compatibility reason as HudCurrencySet.
    [Flags]
    public enum HudChromeSet
    {
        None = 0,

        Profile = 1 << 0,
        Quest = 1 << 1,
        Chat = 1 << 2,
        TopRightButtons = 1 << 3,
        // The 정착지 / go-home medal (UXML: main-hud__homestead-button).
        HomesteadButton = 1 << 4,

        // Convenience composite — the full Main-HUD chrome row. Individual
        // HUDs usually compose their own subset (e.g. Ocean adds HomesteadButton,
        // the Steam build drops Chat) rather than using All directly.
        All = Profile | Quest | Chat | TopRightButtons | HomesteadButton,
    }
}
