---
paths:
  - "FS1/Assets/Scripts/Views/Common/**/*.cs"
  - "FS1/Assets/Scripts/UI/Common/**/*.cs"
  - "FS1/Assets/Scripts/Core/Toast/**/*.cs"
  - "FS1/Assets/Scripts/ViewModels/Common/**/*.cs"
---

# Common UI Components

## TopBarView — currency display

Top-left currencies (Gold/Gem/Crew/Storage) live on a dedicated persistent GameObject (separate UIDocument from the HUDs). `sortingOrder: 1` renders it above the gameplay HUDs (sortingOrder 0).

| Layer | Path |
|---|---|
| UXML | `UI/Common/top-bar.uxml` |
| USS | `UI/Common/top-bar.uss` |
| ViewModel | `ViewModels/Common/TopBarViewModel.cs` |
| View | `Views/Common/TopBarView.cs` |

`TopBarViewModel` should derive its display values from `AccountStore`, `ItemStore`, or a dedicated currency/Application State. External code must not mutate `TopBarView.ViewModel.Gold.Value` directly.

Which pills are visible is **per-HUD**, driven by `IReadOnlyHudOverlayState.CurrentCurrencies` (`HudCurrencySet`): each scene-default HUD installs its set via `overlay.PushBase(...)`, focused overlay HUDs push their own, and `TopBarView` toggles each pill's `hidden` class by `(currencies & flag) != 0`. All four pills (incl. `Storage`, now flag-gated) follow this. See `HUD_COMPOSITION.md`.

To add a new currency slot: follow the procedure documented on the `HudCurrencySet` enum. Do NOT put currencies inside a HUD's UXML / `MainViewModel`.

## ToastMsg — global toast

`ToastMsg.Show(message, duration)` is the only sanctioned entry point. Default duration 3s. The instance is created by `ProjectLifetimeScope`'s `RegisterBuildCallback` and persists via `.DontDestroyOnLoad()`. Never instantiate `ToastMsg` manually or place it in a scene.

`ToastMsg` must initialize its UIDocument elements before handling queued messages. Do not rely on `Start()` timing if `ToastMsg.Show()` can be called in the same frame as instantiation.

`ToastMsg.Show()` is an explicit pragmatic exception to the no-static-access rule. Do not introduce similar static entry points without architecture review.
