---
paths:
  - "FS1/Assets/Scripts/Views/**/*.cs"
  - "FS1/Assets/Scripts/Core/Navigation/**/*.cs"
  - "FS1/Assets/Scripts/Core/Popup/**/*.cs"
  - "FS1/Assets/Scripts/Factories/**/*.cs"
---

# Navigation, HUD, Popup

## Scene flow

**Bootstrap → Login → Homestead ↔ Ocean**.

Scene transitions go through `IGameSceneService` (`LoadLogin` / `LoadHomestead` / `LoadOcean`). `SceneManager.LoadScene` direct calls only inside `BootstrapController` and `GameSceneService` itself.

## Persistent HUD ownership

`MainView`, `TopBarView`, `PopupManager`, `HudManager`, `ToastMsg` are **prefab assets** owned by `ProjectLifetimeScope`. They are never placed directly in gameplay scenes as scene GameObjects; doing so causes duplicate-instance bugs and breaks the DI graph.

- `ToastMsg` is instantiated immediately in `RegisterBuildCallback` (no CMS dependency).
- `MainView` / `TopBarView` / `PopupManager` / `HudManager` are registered by `ProjectLifetimeScope` and instantiated lazily by `ProjectLifetimeScope.OnSceneLoaded` on the first `HomesteadScene` / `OceanScene` load.
- They MUST NOT be resolved during `RegisterBuildCallback`, because they should not appear over BootstrapScene/LoginScene.
- Each prefab is registered with `RegisterComponentInNewPrefab(prefab, Lifetime.Scoped).DontDestroyOnLoad()`.
- Create dependencies before dependents when resolving persistent HUD. Recommended order: `PopupManager`, `HudManager`, `TopBarView`, then `MainView`.

## In-scene HUD (`HudManager`)

Manages full-screen HUD transitions:

```csharp
public sealed class HudManager : MonoBehaviour
{
    public void SetRoot(HudViewBase root);
    public void NavigateTo(HudViewBase target);
    public bool GoBack();
    public bool HandleBackButton();
    public void ForceCloseAll();
    public bool CanGoBack { get; }
}
```

Every navigable HUD view inherits `HudViewBase`. Override hooks:
- `OnEnterHud(object shortcut)` — restore state (`null` = fresh entry).
- `OnLeaveHud()` — return shortcut for state preservation.
- `OnBackRequested()` — return `true` to consume back internally.
- `OnLocaleChanged()` — refresh CMS-text-derived UI.

Visibility is managed via `rootVisualElement.style.display` (not `SetActive`).

## Popups (`PopupManager`)

```csharp
public sealed class PopupManager : MonoBehaviour
{
    public void RegisterPopup(PopupViewBase popup);
    public void UnregisterPopup(PopupViewBase popup);
    public bool HandleBackButton();
    public void ForceCloseAll();
    public bool HasOpenPopups { get; }
}
```

Every popup view inherits `PopupViewBase`:
- UXML: root's first child is `<block>__backdrop` (click → close); backdrop's first child is `<block>__panel` (StopPropagation).
- `root`/`backdrop`/`panel` are lazy-located on the first `OpenPopup()` call.
- `OpenPopup()` shows + registers; `RequestClose()` hides + unregisters.
- `OpenPopupAsync()` returns `Task<bool>` for confirmation dialogs.
- `OnLocaleChanged()` only fires while the popup is open.
- `PopupViewBase` receives `PopupManager` through VContainer injection. It must not use `FindAnyObjectByType<PopupManager>()`.

### Popup creation pattern (Factory)

Popups that take runtime arguments are NEVER created by Views directly.

1. Popup `View` exposes `Bind(viewModel)` and `OpenPopup()`.
2. `XxxViewModelFactory` creates a fresh ViewModel per open call.
3. `XxxFactory` injects `IObjectResolver` + prefab + ViewModelFactory, lazily instantiates/caches the View, creates/binds the ViewModel, then opens the popup.
4. Callers only call `factory.Open(arg)`.

Cached popup Views created by singleton factories must be instantiated under a persistent UI root or explicitly marked `DontDestroyOnLoad`. Do not let a singleton factory cache a scene-owned popup instance unless the factory clears the cache on scene unload.

Factory-created ViewModels that are not registered in VContainer must be disposed by the owning View or Factory when rebinding, closing, or destroying the View.

### Popup UXML structure

```xml
<ui:VisualElement name="my-popup__backdrop" class="popup__backdrop">
    <ui:VisualElement name="my-popup__panel" class="my-popup__panel">
        ...
    </ui:VisualElement>
</ui:VisualElement>
```

Popup prefabs are registered as **assets** on `ProjectLifetimeScope` via `RegisterInstance(prefab)`. Factories decide when to instantiate. Never instantiate a popup with `Object.Instantiate(prefab)` from a View.

USS: `.popup__backdrop` MUST use `position: absolute; left/right/top/bottom: 0;`.

## Back-button priority (in `MainView.Update`)

1. `PopupManager.HandleBackButton()` → close topmost popup
2. `HudManager.HandleBackButton()` → run `OnBackRequested()` then `GoBack()`
3. `viewModel.ToggleMenu()` → default
