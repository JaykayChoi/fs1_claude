---
paths:
  - "FS1/Assets/Scripts/Views/**/*.cs"
  - "FS1/Assets/Scripts/UI/**/*.cs"
---

# MainView Composition

`MainView` (`Views/Main/MainView.cs`) is a slim orchestrator that delegates feature areas to sealed `MainViewSection` subclasses under `Views/Main/Sections/`. Adding a new HUD area means adding a new Section — never inline the logic back into `MainView`.

## Section base

```csharp
public abstract class MainViewSection
{
    protected readonly VisualElement root;
    protected readonly MainViewModel viewModel;

    protected MainViewSection(VisualElement root, MainViewModel viewModel)
    {
        this.root = root;
        this.viewModel = viewModel;
    }

    public abstract void Setup();
    public abstract void Teardown();
    public virtual void OnLocaleChanged() { }
}
```

## Current sections

| Section | Owns |
|---|---|
| `HudHeaderSection` | profile / quest / top-right buttons (unfold, event, mail, inven, extra menu) + expand-row visual + quest reward claim flow (claim → card slide-swap to the next quest; the quest.html SVG burst is implemented but dormant) |
| `ChatSection` | chat panel + channel dropdown + 3-stage chat-msgs toggle |
| `NavButtonsSection` | construct / ocean / homestead / port buttons + scene-and-catalog-aware column visibility + `SceneManager.sceneLoaded` subscription |
| `BottomTraySection` | Storage sentinel + EConstructCategory tabs (Build mode) or Region tabs (PortList mode) + drag-scroll + `BuyFacilityAsync` + `Shortcut` save/restore + `OnBackRequested` + build-category selection notify (View→VM→Service into `BottomTrayState.SelectedBuildCategory` — awaited by the guided tutorial) |

## Bottom Tray Modes

| Mode | Categories | Element source | Notes |
|------|-----------|----------------|-------|
| `Build` | Storage sentinel + EConstructCategory | `CmsFacilityRow` per category | Used in HomesteadScene |
| `PortList` | Region tabs ordered by `Region.No` | `Region.PortNoRows` (CmsPortRow) | Used in OceanScene; no Storage tab |

Population branches inside `BottomTraySection.PopulateBottomTray()` on `BottomTrayMode`. The shared `BottomTrayState` + `BottomTrayService` provide the single open/close + blocker-key contract (`"BottomTray"`).

## Section lifecycle contract

- Each section takes `(VisualElement root, MainViewModel viewModel, ...extra services)` in its constructor.
- `MainView.Start` creates each section then calls `Setup()` (Query + Bind + initial refresh).
- `MainView.OnDestroy` calls `Teardown()` (Unbind only — sections are managed C# objects, not MonoBehaviours).
- `MainView` forwards `OnLocaleChanged` / `OnEnterHud` / `OnLeaveHud` / `OnBackRequested` to the appropriate section. Sections that don't care override nothing.
- Extra services (e.g. `IInteractionState`, `IGameSceneService`, `LocalizedString storageLabel`) come from `MainView`'s `[Inject] Construct` and are passed to the relevant section's constructor.

## MainView keeps only

- `[Inject] Construct(...)` dependency injection
- Section creation + lifecycle
- ESC routing (`Popup` → `Hud` → `Menu` toggle in `Update`)
- HUD hooks: `OnLocaleChanged`, `OnEnterHud`, `OnLeaveHud`, `OnBackRequested` — pure delegation
- `FacilityClickHandler.FacilityClicked` subscription → `popupFactory.Open`
- Safe-area padding on the HUD root (`main-hud`) via `FS1.Core.UI.SafeArea.ApplyAsPadding`, re-applied on the root's `GeometryChangedEvent` with a last-applied-insets guard, so HUD blocks clear a display cutout

If `MainView.cs` grows past ~150 lines, look for inline logic that should be in a section.
