---
paths:
  - "FS1/Assets/Scripts/Views/**/*.cs"
  - "FS1/Assets/Scripts/UI/**/*.cs"
---

# HUD Composition

Two-layer model:

1. **One always-on VISUAL chrome UIDocument** — `HudChromeView` — owns every persistent screen-edge element (currencies, overlay title/close, profile, quest, chat, top-right buttons, and ALL corner nav medals) inside a single `main-hud__safe-frame`. It is NOT a `HudViewBase` and never sits on the `HudManager` stack; it is always present and shows/hides each region per active scene by a flag set, `HudChromeSet`.
2. **A thin scene-root `HudViewBase` per gameplay scene** — `HomesteadHud`, `OceanHud`, `PortHudView` — managed by `HudManager`. **Invariant: every gameplay scene has a root HudViewBase** (this is the project's core HUD-navigation rule; do not reintroduce a rootless scene). The Home/Ocean roots own NO pixels (their `.uxml` are empty); their whole job is the per-scene NON-VISUAL work: declare which chrome regions/currencies show (`OnEnterHud` → `overlay.PushBase`), route world facility taps, and carry the bottom-tray shortcut. `PortHudView` additionally paints the port background.

## Pieces

| Piece | Type | Owns |
|---|---|---|
| `HudChromeView` (`Views/Common`) | standalone persistent view, one always-on UIDocument at **sortingOrder 1** (above the order-0 feature HUDs so the folded currency/title/close paint over a focused overlay) | The entire persistent chrome inside one `main-hud__safe-frame`: currency pills + overlay title/close, profile, quest, chat bar, top-right buttons, and ALL corner medals (정착지, harvest-all/construct/ocean, return-home/cur-pos/port-list) in one `main-hud__nav-btns` row. Hosts the chrome sections; toggles each region + pill by `HudChromeSet`. |
| `HomesteadHud` (`Views/Homestead`) | `HudViewBase`, persistent, **empty UXML** | Homestead scene root. `OnEnterHud` declares the scene's `HudChromeSet` via `PushBase`, wires facility-click routing, restores the tray shortcut; `OnBackRequested` → tray. No visible medals (they live in chrome). |
| `OceanHud` (`Views/Ocean`) | `HudViewBase`, persistent, **empty UXML** | Ocean scene root. Same shape as `HomesteadHud` with the Ocean flag set. |
| `PortHudView` (`Views/Port`) | `HudViewBase`, persistent | Port scene root: painted full-screen background + port-name root at **sortingOrder -1** so the chrome renders on top. Its base entry is installed by `PortHudService`, not by the HUD itself. |
| `BottomTrayView` (`Views/Common`) | standalone persistent view, sortingOrder 0 | The bottom tray (`BottomTraySection`) — Build mode in Homestead, PortList mode in Ocean. Independent of the chrome (it is NOT part of any top-bar). Insets its inner content from `SafeAreaState`; the slab itself is full-bleed. |
| `SafeAreaDriver` (`Core/UI`) | `ITickable` entry point, singleton | The single safe-area authority: polls `Screen.safeArea` + `Screen.orientation`, diffs, writes panel-unit insets to `SafeAreaState`. Sole recompute trigger. |
| `SafeAreaState` (`Models/Application`) | Application State, singleton | Single source of truth for the insets (`ReactiveProperty<Vector4>`, `x=left y=right z=top w=bottom`). Written by `SafeAreaDriver`; read by `HudChromeView` + `BottomTrayView`. |
| `HudInputDriver` (`Core/Navigation`) | `ITickable`, singleton | The single ESC / back-button driver (`Popup` → `Hud` → `Menu`), gated by `IsShortcutBlocked`. |

All persistent views are registered in `ProjectLifetimeScope` as `RegisterComponentInNewPrefab(...).DontDestroyOnLoad()` and created lazily by `PersistentHudCoordinator` on the first gameplay-scene load. They share one `PanelSettings` asset (one panel) so tutorial element-name resolution (`root.panel.visualTree.Q`) spans all documents.

## Safe area

Centralized — mechanics live in the `SafeAreaDriver` / `SafeAreaState` / `HudChromeView.OnSafeInsetsChanged` comments; the rule that matters here: there is **no `GeometryChangedEvent` safe-area path**, and orientation is part of the driver's diff key because a same-pixel landscape↔landscape notch flip moves `Screen.safeArea` but fires no geometry event. `HudChromeView` pins the four edges of the single `main-hud__safe-frame` (a `position:absolute` positioned ancestor) so the whole chrome region — including the absolutely-positioned corner blocks — clears the cutout.

## Per-scene declaration (the flag mechanism)

Each gameplay scene's root HUD declares, in its `OnEnterHud`, which chrome regions + currency pills it wants by installing a stack-owned base entry: `overlay.PushBase(HudChromeSet)`. `HudChromeSet` is a **single** flag set carrying BOTH region bits (Profile/Quest/Chat/TopRightButtons/HomesteadButton/HomesteadBottomButtons/OceanBottomButtons) AND currency bits (Gold/Gem/Crew/Storage, high bits). `HudChromeView` subscribes `HudOverlayState.CurrentChrome` and toggles every region + pill's `hidden` class by `(set & flag) != 0`, never inspecting which scene is active. Exact per-scene sets + the `#if !FS1_STEAM_RELEASE` chat gate live in `HomesteadHud`/`OceanHud`.`OnEnterHud` and `PortHudService.Open`; the "add a flag" procedure lives on the `HudChromeSet` enum comment.

- Homestead: `Gold|Gem|Crew|Storage` + `Profile|Quest|TopRightButtons|HomesteadBottomButtons` (+ `Chat` outside the Steam release build).
- Ocean: `Gold|Gem` + `Profile|Quest|TopRightButtons|HomesteadButton|OceanBottomButtons` (+ `Chat`).
- Port: `Gold|Gem` + `Profile|Quest|TopRightButtons|HomesteadButton` (+ `Chat`) — installed by `PortHudService.Open`, not the HUD.

A focused overlay HUD pushes a feature entry declaring `HudChromeSet.None` (all chrome hides — only the currency/title/close it OR's back in remain); popping it restores the scene root's base. **Mail (`MailHudView` via `MailHudService.PushLocalized`) is the only focused overlay HUD, so it is the SOLE user of the shared chrome title + close-X (`top-bar__port-center` / `top-bar__close-button`).** Inn and the Ocean port card are `PopupViewBase` popups with their OWN close buttons (`inn-popup__close`, `port-popup__close-button`) — not the chrome close — and the Port *scene* root (`PortHudView` via `PortHudService.Open`) installs a `PushBase` entry with NO overlay title or close-X at all. So a change to the chrome close-X affects Mail only; restyling Inn/Port close requires editing their own popup UXML/USS. `HudChromeSet.HomesteadBottomButtons` / `OceanBottomButtons` are scene-exclusive (only the matching scene ORs its group) so the two medal groups in the single nav row never render together; they are intentionally NOT in `HudChromeSet.AllChrome`.

## UXML structure (`hud-chrome.uxml`)

Root (`hud-chrome`, class `main-hud screen`, picking Ignore) holds one child `main-hud__safe-frame` (`position:absolute`, pinned to the insets). Inside it: the currency strip `top-bar__res-row` (`top-bar__pill--{gold,gem,crew,storage}`), the overlay `top-bar__port-center` (title + flag) and `top-bar__close-row`, `main-hud__profile`, `main-hud__quest`, `main-hud__chat-bar`, `main-hud__top-right`, and the **single** bottom-right `main-hud__nav-btns` row (exactly one panel-wide — preserves the tutorial resolver's first-match invariant). That row holds three flag-toggled groups:

- `main-hud__homestead-bottom-group` (`HomesteadBottomButtons`): harvest-all / construct / ocean. Homestead only.
- `main-hud__ocean-bottom-group` (`OceanBottomButtons`): return-home(귀항) / cur-pos / port-list. Ocean only.
- `main-hud__homestead-col` (`HomesteadButton`): the 정착지 medal. Ocean + Port.

`homestead-hud.uxml` / `ocean-hud.uxml` are intentionally EMPTY (the scene roots own no pixels) — any medal markup there would double-render the chrome medals and break the single-`main-hud__nav-btns` invariant. All `main-hud__*` names are verbatim so section `Q` queries and the tutorial element-name maps keep resolving.

## Sections

`MainViewSection` (`Views/Main/Sections/MainViewSection.cs`) is the shared base — `Setup()` / `Teardown()` / `OnLocaleChanged()` contract (details in its header). The owning view constructs each section against its own document root, primes on `Setup`, unbinds on `Teardown`, and fans `OnLocaleChanged`. `MainViewModel` is one project-level singleton shared across all sections.

| Section | Hosted by | Owns |
|---|---|---|
| `HudHeaderSection` | `HudChromeView` | profile / quest / top-right buttons + expand-row + quest reward claim flow (slide-swap). Quest visibility uses the `main-hud__quest--section-hidden` class (NOT inline `style.display`), so the chrome `HudChromeSet.Quest` flag (`.hidden`) and the cinematic section-hide can't race. |
| `ChatSection` | `HudChromeView` | chat bar + channel dropdown. **Sole writer of the chat-bar `hidden` class** — folds the `HudChromeSet.Chat` flag (read from the injected overlay state) with tray-open / popup-open / `UnlockNoChat` into one decision. Chat is therefore absent from `HudChromeView`'s region table. |
| `SettlementSection` | `HudChromeView` | the 정착지 button → `LoadHomesteadFromGameAsync` + label. Hides on tray-open via `main-hud__medal-col--tray-hidden` (a class DISTINCT from the `.hidden` that `HudChromeView` toggles by the `HomesteadButton` flag, to avoid a same-element race). |
| `HomesteadBottomButtonsSection` | `HudChromeView` | harvest-all / construct / ocean buttons + ocean red-dot + tray-open hide of its cols; unlock-gated via `UnlockBinder`. The group wrapper's flag `.hidden` is `HudChromeView`'s. |
| `OceanBottomButtonsSection` | `HudChromeView` | return-home / cur-pos / port-list buttons + tray-open hide. Its four pass-through deps (`IBottomTrayService`, `ICameraFollowService`, `ConfirmPopupFactory`, `IPortNavigationService`) are PROJECT-scope Singletons, so the always-on chrome resolves them with no scene-lifetime conflict. |
| `BottomTraySection` | `BottomTrayView` | Storage sentinel + category tabs + drag-scroll + `BuyFacilityAsync` + `Shortcut` save/restore + `OnBackRequested` |

**Multi-writer rule:** when an element's visibility has more than one owner (chrome flag + another condition), the owners MUST use DISTINCT display:none classes or a single folding writer — never two writers toggling the same `.hidden`. Live examples: quest (`--section-hidden`), 정착지 (`--tray-hidden`), chat (single folding writer).

## Unlock gating

CMS `unlock`-gated elements go through the common unlock system (`Models/Application`): `IUnlockService` reads `CmsUnlockRow` via `ICmsProvider`, dispatches by `EUnlockType` to an `IUnlockEvaluator` (only `MainQuestUnlockEvaluator` today), raises `UnlockChanged` on `ITrackStore.MainQuestChanged`/`Loaded`. `MainViewModel` exposes the `IsUnlockVisible`/`IsUnlocked`/`TryActivate` facade. `UnlockBinder` (`Views/Common`) wires one `<Button>` per unlock — it OWNS the click (a locked-but-visible tap shows the `CommonUI/Loc_FeatureNotYetAvailable` toast) and is the SINGLE writer of its target's `hidden` class. Pass the real handler as the binder's `onUnlocked` (remove any prior direct `.clicked +=`, or a locked tap double-fires). The const unlock→element map lives in `UnlockBinder`.

## Bottom Tray Modes

| Mode | Categories | Element source | Scene |
|------|-----------|----------------|-------|
| `Build` | Storage sentinel + EConstructCategory | `CmsFacilityRow` per category | Homestead (construct button) |
| `PortList` | Region tabs ordered by `Region.No` | `Region.PortNoRows` | Ocean (port-list button); no Storage tab |

`BottomTraySection.PopulateBottomTray()` branches on `BottomTrayMode`. Shared `BottomTrayState` + `BottomTrayService` own the open/close + blocker key (`"BottomTray"`). Tray state is intentionally dropped on a scene swap (the coordinator closes it); the overlay leave/return shortcut path is separate (`HudManager` history).

## Scene → root-HUD routing

`PersistentHudCoordinator`:
- First gameplay-scene load: creates the persistent HUD (resolve order `PopupManager`, `HudManager`, `HudChromeView`, `BottomTrayView`, `HomesteadHud`, `OceanHud`, then `PortHudView`/`MailHudView`), selects the scene root by active scene name, and `SetRoot` + `OnEnter`s **only** that one. The always-on chrome renders regardless.
- On `activeSceneChanged` (fires while the old scene is still active), guarded to run after the HUD exists: `ForceCloseAll` → outgoing `OnLeave` → for Port, route through `PortHudService.Open/Close` → `SetRoot(incoming)` + `OnEnter`. The HUDs do NOT call `SetRoot(this)` — root ownership lives in the coordinator.

ESC/back lives in `HudInputDriver` (one instance): `PopupManager.HandleBackButton` → `HudManager.HandleBackButton` (`currentView.OnBackRequested()` then `GoBack()`) → `viewModel.ToggleMenu()`. The scene root's `OnBackRequested` returns `bottomTray.OnBackRequested()`, so an open tray closes on ESC through the normal chain (no special rootless fallback — every scene has a root).
