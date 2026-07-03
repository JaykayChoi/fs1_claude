---
paths:
  - "FS1/Assets/Scripts/Views/Common/**/*.cs"
  - "FS1/Assets/Scripts/UI/Common/**/*.cs"
  - "FS1/Assets/Scripts/Core/Toast/**/*.cs"
  - "FS1/Assets/Scripts/ViewModels/Common/**/*.cs"
---

# Common UI Components

## Currency display

Top-left currencies (Gold/Gem/Crew/Storage) and the overlay title/close row are part of the consolidated always-on `HudChromeView` (one UIDocument, sortingOrder 1) — they are NOT a separate top-bar document. The chrome sits at sortingOrder 1 (ABOVE the order-0 feature HUDs such as Mail/Inn) so the folded currency pills + overlay title/close render ON TOP of a focused overlay, staying visible while a full-screen HUD like Mail is open. (A focused overlay declares `HudChromeSet.None`, hiding profile/quest/medals; only currencies + title/close remain, and they must paint over the overlay.) The pill strip (`top-bar__res-row`) and the title/close row (`top-bar__port-center` / `top-bar__close-row`) live inside `HudChromeView`'s single `main-hud__safe-frame`; the element names keep the `top-bar__*` prefix verbatim.

| Layer | Path |
|---|---|
| UXML | `UI/Common/hud-chrome.uxml` (the `top-bar__*` elements inside `main-hud__safe-frame`) |
| ViewModel | `ViewModels/Common/TopBarViewModel.cs` (supplies the currency label strings) |
| View | `Views/Common/HudChromeView.cs` (`SetupTopBar` queries + binds the pills, title, and close) |

`TopBarViewModel` derives its display values from `AccountStore`, `ItemStore`, or a dedicated currency/Application State. External code must not mutate `TopBarViewModel.Gold.Value` directly.

Which pills are visible is **per-scene**, driven by `IReadOnlyHudOverlayState.CurrentChrome` (`HudChromeSet`): the scene's root HUD installs its set in `OnEnterHud` via `overlay.PushBase(HudChromeSet)`, focused overlay HUDs push their own, and `HudChromeView` toggles each pill's `hidden` class by `(set & flag) != 0`. Currency flags are the high bits of the SINGLE `HudChromeSet` enum (Gold/Gem/Crew/Storage) — there is no separate currency enum. All four pills (incl. `Storage`, flag-gated) follow this. See `HUD_COMPOSITION.md`.

To add a new currency slot: follow the procedure documented on the `HudChromeSet` enum (currency flags live there now). Do NOT put currencies inside a HUD's UXML / `MainViewModel`.

## Close button (shared)

Every dismiss button — popup corners and the overlay chrome — MUST use the shared `.common__close-btn` class (the close.png sticker icon). Do NOT author a bespoke circular/glyph close button per popup. Put the class on the `<ui:Button>` and **give it no `text` attribute** (the icon is the X — a Unity `Button` renders its own text, so a `✕` would draw on top of the icon as a doubled X). Let the shared rule own the icon, size (60×60), and hover; the popup's own class keeps only position/spacing — the `class="common__close-btn <popup>__close"` pattern.

| Layer | Path |
|---|---|
| Component | `UI/Common/common.uss` → `.common__close-btn` (icon + size + hover; `color: transparent` hides any `✕` a consumer still has in its UXML `text` — a Unity `Button` renders its own text, so there is no child label to hide). A consumer may shrink the size with a higher-specificity (two-class) selector — e.g. `.common__close-btn.port-popup__close-button` → 33.33px (`port-popup-view.uss:77-80`; 60 ÷ 1.8, counter-scaling the port popup panel's `scale: 1.8` so the icon still renders ~60px on screen — see `UI_TOOLKIT.md` §USS vs CSS gotchas). |
| Icon asset | `Resources/Art/UI/Icons/icon-close.png` |
| Example | `UI/Login/save-list-view.{uxml,uss}` (shared visual + `save-list__close-button` for position only) |

The HUD chrome's overlay close-X (`top-bar__close-button`, used by Mail only) carries the same icon via its own rule in `hud-shared.uss`; see `HUD_COMPOSITION.md`.

## ToastMsg — global toast

`ToastMsg.Show(message, duration)` is the only sanctioned entry point. Default duration 3s. The instance is created by `ProjectLifetimeScope`'s `RegisterBuildCallback` and persists via `.DontDestroyOnLoad()`. Never instantiate `ToastMsg` manually or place it in a scene.

`ToastMsg` must initialize its UIDocument elements before handling queued messages. Do not rely on `Start()` timing if `ToastMsg.Show()` can be called in the same frame as instantiation.

`ToastMsg.Show()` is an explicit pragmatic exception to the no-static-access rule. Do not introduce similar static entry points without architecture review.
