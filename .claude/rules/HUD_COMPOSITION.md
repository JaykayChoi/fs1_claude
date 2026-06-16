---
paths:
  - "FS1/Assets/Scripts/Views/**/*.cs"
  - "FS1/Assets/Scripts/UI/**/*.cs"
---

# HUD Composition

The gameplay HUD is split into **scene-default HUDs** that own only their own buttons, plus a **shared persistent chrome layer** whose regions are toggled per-HUD by a flag set — mirroring how the TopBar currency pills are toggled by `HudCurrencySet`.

## Pieces

| Piece | Type | Owns |
|---|---|---|
| `HomesteadHud` (`Views/Homestead`) | `HudViewBase`, persistent | Homestead nav buttons only (harvest-all / construct / sail) via `HomesteadNavSection`. Scene-default in `HomesteadScene`. |
| `OceanHud` (`Views/Ocean`) | `HudViewBase`, persistent | Ocean nav buttons only (cur-pos / port-list) via `OceanNavSection`. Scene-default in `OceanScene`. |
| `HudChromeView` (`Views/Common`) | standalone persistent view | Shared chrome: profile, quest, chat bar, top-right buttons, settlement button — hosted as `MainViewSection` subclasses. Toggles each region by `HudChromeSet`. |
| `BottomTrayView` (`Views/Common`) | standalone persistent view | The bottom tray (`BottomTraySection`), shared by both HUDs (Build mode in Homestead, PortList mode in Ocean). |
| `TopBarView` (`Views/Common`) | standalone persistent view | Currency pills (`HudCurrencySet`) + overlay title/close row. |
| `HudInputDriver` (`Core/Navigation`) | `ITickable`, singleton | The single ESC / back-button driver (`Popup` → `Hud` → `Menu`), gated by `IsShortcutBlocked`. |

All persistent views are registered in `ProjectLifetimeScope` as `RegisterComponentInNewPrefab(...).DontDestroyOnLoad()` and instantiated lazily by `PersistentHudCoordinator` on the first gameplay-scene load. They share one `PanelSettings` asset (one panel) so tutorial element-name resolution (`root.panel.visualTree.Q`) spans all documents.

## Per-HUD declaration (the flag mechanism)

Each scene-default HUD declares which currency pills and which chrome regions it shows, in **one place** — `OnEnterHud`:

```csharp
protected override void OnEnterHud(object shortcut)
{
    var chrome = HudChromeSet.Profile | HudChromeSet.Quest | HudChromeSet.TopRightButtons;
#if !FS1_STEAM
    chrome |= HudChromeSet.Chat;   // chat is excluded from the Steam/offline build
#endif
    baseScope = overlay.PushBase(HudCurrencySet.All, chrome);   // Homestead: 4 currencies
}
```

`overlay.PushBase(currency, chrome)` installs a **stack-owned base entry** on `HudOverlayState` (disposed in `OnLeaveHud`). `TopBarView` reads `CurrentCurrencies` and `HudChromeView` reads `CurrentChrome`; each toggles its elements' `hidden` class by `(set & flag) != 0`, never inspecting which HUD is active. A focused overlay HUD (Inn/Market/Mail) pushes a feature entry on top declaring `HudChromeSet.None` (all chrome hides) + `GoldGemStorage`; popping it restores the base HUD's sets.

- Homestead base: `HudCurrencySet.All` (Gold/Gem/Crew/Storage) + `Profile|Quest|Chat|TopRightButtons`.
- Ocean base: `Gold|Gem` + `Profile|Quest|Chat|TopRightButtons|HomesteadButton`.
- Port base (`PortScene` root): `GoldGemStorage` + `HudChromeSet.None`. Unlike the two above, the Port HUD is **not** a scene-default that declares its sets in `OnEnterHud` — its base entry is installed by `PortHudService.Open` when the coordinator roots it on `PortScene` (see "Scene → root-HUD routing"). `PortHudView`'s `OnEnterHud`/`OnLeaveHud` stay **empty**, so an Inn/Market overlay round-trip (`NavigateTo`/`GoBack`) never disturbs `PortHudState.IsActive` or the city-name label.

To add a chrome region: add a flag to `HudChromeSet`, an element to `hud-chrome.uxml`, a section + query/toggle in `HudChromeView`, and OR the flag into the HUDs that want it. (Same procedure shape as adding a `HudCurrencySet` pill.)

## Section base

`MainViewSection` (`Views/Main/Sections/MainViewSection.cs`) is the shared base for every hosted section (`HudHeaderSection`, `ChatSection`, `SettlementSection`, `HomesteadNavSection`, `OceanNavSection`, `BottomTraySection`):

```csharp
public abstract class MainViewSection
{
    protected readonly VisualElement root;
    protected readonly MainViewModel viewModel;
    protected MainViewSection(VisualElement root, MainViewModel viewModel) { ... }
    public abstract void Setup();
    public abstract void Teardown();
    public virtual void OnLocaleChanged() { }
}
```

The owning view constructs each section against **its own** document root, calls `Setup()` (Query + Bind + initial refresh), `Teardown()` on destroy (Unbind only — sections are managed C# objects), and fans `OnLocaleChanged` out to them. `MainViewModel` is a single project-level singleton shared across all HUD views and sections.

## Hosted sections

| Section | Hosted by | Owns |
|---|---|---|
| `HudHeaderSection` | `HudChromeView` | profile / quest / top-right buttons (unfold, event, mail, storage, extra-menu) + expand-row + quest reward claim flow (slide-swap; the burst is implemented but dormant) |
| `ChatSection` | `HudChromeView` | chat bar + channel dropdown + chat-msgs toggle |
| `SettlementSection` | `HudChromeView` | the settlement (정착지) button → `LoadHomesteadFromGameAsync` + `Loc_Nav_Homestead` label |
| `HomesteadNavSection` | `HomesteadHud` | harvest-all / construct / sail buttons + ocean red-dot + bottom-tray-open hide |
| `OceanNavSection` | `OceanHud` | cur-pos / port-list buttons + bottom-tray-open hide |
| `BottomTraySection` | `BottomTrayView` | Storage sentinel + EConstructCategory tabs (Build) or Region tabs (PortList) + drag-scroll + `BuyFacilityAsync` + `Shortcut` save/restore + `OnBackRequested` + build-category notify |

## Bottom Tray Modes

| Mode | Categories | Element source | Notes |
|------|-----------|----------------|-------|
| `Build` | Storage sentinel + EConstructCategory | `CmsFacilityRow` per category | HomesteadScene (construct button) |
| `PortList` | Region tabs ordered by `Region.No` | `Region.PortNoRows` (CmsPortRow) | OceanScene (port-list button); no Storage tab |

`BottomTraySection.PopulateBottomTray()` branches on `BottomTrayMode`. Shared `BottomTrayState` + `BottomTrayService` provide the single open/close + blocker-key contract (`"BottomTray"`). `BottomTrayView` exposes `GetShortcut()` / `RestoreShortcut(object)` / `OnBackRequested()`, which the two HUDs call from `OnLeaveHud` / `OnEnterHud` / `OnBackRequested` to preserve the tray open/mode/category across scene swaps.

## Scene → root-HUD routing

`PersistentHudCoordinator`:
- On first gameplay-scene load, creates the persistent HUD (resolve order: `PopupManager`, `HudManager`, `TopBarView`, `HudChromeView`, `BottomTrayView`, `HomesteadHud`, `OceanHud`, then the overlay HUDs), selects the root HUD by `SceneManager.GetActiveScene().name`, and calls `SetRoot` + `OnEnter(null)` on **only** that one.
- On `activeSceneChanged` (NOT `sceneLoaded` — it fires while the old scene is still active), guarded to run only after the HUD exists, swaps the root: `ForceCloseAll` → outgoing `OnLeave` → `SetRoot(incoming)` → incoming `OnEnter`.
- `PortScene` is a special root case. It is UI-only (no scene-default HUD prefab of its own); its root HUD is the existing Port HUD. On the `activeSceneChanged` swap into `PortScene`, the coordinator runs the same teardown, then calls `IPortHudService.Open(IReadOnlyPortHudState.CurrentPort)` — which installs the Port base entry (`GoldGemStorage` + `HudChromeSet.None`), `SetRoot`s `PortHudView`, and sets `PortHudState.IsActive` — and tracks `PortHudView` as the current root. `GameSceneService.LoadPortAsync(port)` seeds `CurrentPort` before the gated swap. `PortScene` is never the first gameplay scene (always reached from Homestead/Ocean), so it needs no creation-path handling. Leaving `PortScene` (return navigation) is not yet wired — its exit must route through `PortHudService.Close()` to clear `IsActive` + dispose the base entry, never a bare `ForceCloseAll`.

The HUDs do **not** call `SetRoot(this)` themselves; root ownership lives in the coordinator. ESC/back lives in `HudInputDriver` (one instance), not on the HUDs.
