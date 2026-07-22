using System;

namespace FS1.Models.Application
{
    // Single bitmask of everything the currently-active HUD entry declares should be visible:
    // both the shared "chrome" REGIONS (profile / quest / chat / top-right / corner medals) AND
    // the currency PILLS (gold / gem / crew / storage). One value lives on the overlay-state
    // entry alongside the title, so the HUD that owns the stack top declares ALL its visibility
    // requirements at once. HudChromeView reads the aggregated value through
    // IReadOnlyHudOverlayState.CurrentChrome and toggles each region/pill .hidden by (set & flag);
    // it never inspects which feature is on top. (Currency pills and chrome regions were two
    // separate enums — HudChromeSet + the former HudCurrencySet — collapsed into this one because
    // every push site already declared both together and they are read by the same View.)
    //
    // Chrome regions = the elements that used to live inside MainView and are now a shared
    // persistent layer: the profile card, the quest card, the chat bar, the top-right button
    // cluster, and the 정착지 / go-home button. Currency pills = the four top-left resource cells.
    // Each base HUD (Homestead / Ocean / Port) turns on the subset it wants; focused overlay HUDs
    // (Inn / Mail) declare only the pills they keep (chrome regions off) so all chrome hides while
    // they are on top — matching the pre-refactor behavior where the whole MainView hid.
    //
    // Adding a new chrome region OR currency pill means:
    //   1. Add a flag here (next free power of two — keep currency bits in the high group).
    //   2. Add the element to hud-chrome.uxml and a section/pill + query/toggle in HudChromeView.
    //   3. Update each HUD's base declaration (PushBase / Push / PushLocalized) if it should show it.
    // Bit assignment is intentionally stable (not "the last enum value + 1") so saved data,
    // network payloads, or editor inspectors that ever serialize this set stay forward/backward
    // compatible.
    [Flags]
    public enum HudChromeSet
    {
        None = 0,

        // --- Chrome regions (low bits) ---
        Profile = 1 << 0,
        Quest = 1 << 1,
        Chat = 1 << 2,
        TopRightButtons = 1 << 3,
        // The 정착지 / go-home medal (UXML: main-hud__homestead-button).
        HomesteadButton = 1 << 4,
        // The Homestead-scene medal group inside the single bottom-right nav row
        // (harvest-all / construct / ocean). UXML: main-hud__homestead-bottom-group.
        // Only HomesteadScene turns this on, so the group never coexists with OceanBottomButtons.
        HomesteadBottomButtons = 1 << 5,
        // The Ocean-scene medal group inside the same nav row (return-home / cur-pos /
        // port-list). UXML: main-hud__ocean-bottom-group. Only OceanScene turns this on.
        OceanBottomButtons = 1 << 6,
        // The friend-visit medal group inside the same nav row: a SINGLE 돌아가기 (go-home)
        // medal shown only while visiting a friend's homestead (IReadOnlyFriendVisitState.
        // IsVisiting). UXML: main-hud__visitor-bottom-group. Scene-exclusive with the two groups
        // above — HomesteadHud's visitor PushBase set omits both of them — so at most one of the
        // three medal groups ever renders in the single nav row. This consumes the reserved 1<<7
        // gap the currency-pill comment below mentions.
        VisitorBottomButtons = 1 << 7,

        // --- Currency pills (high bits, folded in from the former HudCurrencySet) ---
        // Distinct high bits so the pill flags never collide with a chrome-region bit. The
        // former 1<<7 spacer gap is now the VisitorBottomButtons chrome region above; the pills
        // still start at 1<<8, keeping the two groups on distinct bit ranges (a future chrome
        // region would take 1<<12+ or a freed low bit, never a pill bit).
        Gold = 1 << 8,
        Gem = 1 << 9,
        Crew = 1 << 10,
        // Storage — the 4th currency cell (used/total Goods capacity). Flag-gated like the
        // other pills (Homestead shows it, Ocean hides it). The over-capacity red modifier on
        // the inner label is independent of this visibility flag.
        Storage = 1 << 11,

        // Convenience composites — kept so call sites read declaratively instead of OR-ing raw
        // flags at every push site.
        // Currency-only sets (the former HudCurrencySet composites):
        GoldAndGem = Gold | Gem,
        GoldGemStorage = Gold | Gem | Storage,
        AllCurrencies = Gold | Gem | Crew | Storage,
        // The full Main-HUD chrome row (regions only — no pills, no scene-exclusive medal groups).
        // Individual HUDs usually compose their own subset (e.g. Ocean adds HomesteadButton, the
        // Steam build drops Chat) rather than using AllChrome directly. The two scene-exclusive
        // medal groups (HomesteadBottomButtons / OceanBottomButtons) are intentionally NOT in it —
        // each scene ORs in only its own group.
        AllChrome = Profile | Quest | Chat | TopRightButtons | HomesteadButton,
    }
}
