---
paths:
  - "**/*.cs"
  - "**/*.csx"
  - "**/*.uxml"
  - "**/*.uss"
---

# FS1 Client Architecture & UI Guide

> Single source of truth for the FS1 Unity client. Update whenever architecture, patterns, or UI conventions change.

## 1. Project Overview and Core Tech Stack

* **Engine & Language**: Unity 6 (C#)
* **Architecture Pattern**: MVVM (Model - View - ViewModel)
* **DI Container**: VContainer (codegen-based, high-performance, Unity 6 officially compatible)
* **UI Framework**: Unity UI Toolkit (UXML, USS) + UGUI (World Space UI only)
* **Server Communication**: HTTP/REST via `ClientNetwork` singleton (`UnityWebRequest` + `Newtonsoft.Json`)
* **JSON Serialization**: Newtonsoft.Json (all network request/response serialization)
* **Async Processing**: C# standard `async/await` (`System.Threading.Tasks.Task`) — UniTask is NOT used
* **Static Data (Design Data)**: CMS pipeline — auto-generated from Excel → C# (`FS1.Cms` namespace)
* **Design/Domain Knowledge**: Reference design docs via NotebookLM

### Build Targets
- **Mobile** (primary)
- **PC** (Steam)
- No web build

---

## 2. Project Folder Structure & Namespaces

```
Assets/Scripts/
├── Core/                    # Core infrastructure
│   ├── Base/                # ViewModelBase, ReactiveProperty<T>
│   ├── Config/              # GameConfig (ScriptableObject)
│   ├── DI/                  # VContainer LifetimeScope (ProjectLifetimeScope)
│   ├── Navigation/          # HudManager, HudViewBase, IHudView
│   ├── Popup/               # PopupManager, PopupViewBase, IPopupView
│   └── Utility/             # Helper classes (PlaceholderSprites, etc.)
│   BootstrapController.cs   # (Core root) App entry point
├── Models/                  # Stores (AccountStore, etc.) — server data persistence via DI
├── ViewModels/              # Per-screen ViewModel (pure C#)
│   ├── Common/              # Shared ViewModels (TopBarViewModel)
│   ├── Login/
│   └── Main/
├── Views/                   # View Controllers (MonoBehaviour)
│   ├── Common/              # Shared Views (TopBarView)
│   ├── Login/
│   └── Main/
├── UI/                      # UXML + USS files
│   ├── Login/
│   ├── Main/
│   └── Common/              # Shared components (buttons, bars, popup-base)
├── Game/                    # Gameplay systems (World, Player, Camera, Debug)
├── Cms/                     # Design data (Excel → auto-generated tables + manual CmsProvider)
├── Network/                 # Server communication (ClientNetwork, HTTP transport, protocol DTOs)
├── Test/                    # Integration and unit tests
└── Editor/                  # Editor-only tools and importers

Assets/
├── Prefabs/UI/WorldSpace/   # UGUI prefabs (damage text, health bar)
└── Resources/Art/UI/        # Backgrounds, Icons, Sprites, Fonts
```

### Namespace Conventions

```csharp
namespace FS1.Core                // Core root (BootstrapController)
namespace FS1.Core.Base           // ViewModelBase, ReactiveProperty<T>
namespace FS1.Core.Config         // GameConfig
namespace FS1.Core.DI             // ProjectLifetimeScope
namespace FS1.Core.Navigation     // HudManager, HudViewBase, IHudView
namespace FS1.Core.Popup          // PopupManager, PopupViewBase, IPopupView
namespace FS1.ViewModels          // All ViewModels
namespace FS1.ViewModels.Common   // Shared ViewModels (TopBarViewModel)
namespace FS1.ViewModels.Login    // Login view models
namespace FS1.ViewModels.Main     // Main view models
namespace FS1.Views               // All View Controllers
namespace FS1.Views.Common        // Shared Views (TopBarView)
namespace FS1.Views.Login         // Login views
namespace FS1.Views.Main          // Main views
```

---

## 3. MVVM Architecture Details

Strict MVVM pattern to reduce coupling and increase testability.

### A. View (UI Toolkit + UGUI)

* **Role**: Visually displays data and receives input. Never contains business logic.
* **Components**:
    * `UXML` (layout) and `USS` (styling) — Screen UI: menus, inventory, shop, etc.
    * `UGUI` — World space UI: damage text, health bars, minimap, etc.
    * `View Controller (MonoBehaviour)`: Queries UXML elements, subscribes to ViewModel `ReactiveProperty` events, forwards UI events to ViewModel methods.
    * Full-screen in-scene HUD views extend `HudViewBase` (see Section 7).

### B. ViewModel

* **Role**: Manages View state and mediates between Model and View.
* **Characteristics**:
    * Pure C# classes — no UI Toolkit dependencies.
    * Inherits `ViewModelBase` for lifecycle management.
    * Exposes state via `ReactiveProperty<T>`.
    * Calls `ClientNetwork.Instance` for server requests. Stores are injected via VContainer constructor.

#### ViewModel Lifecycle

```csharp
public abstract class ViewModelBase : IDisposable
{
    public virtual Task InitializeAsync(object parameter = null) => Task.CompletedTask;
    public virtual void OnAppearing() { }
    public virtual void OnDisappearing() { }
    public virtual void Dispose() { }
}
```

#### Data Binding (ReactiveProperty)

A lightweight `ReactiveProperty<T>` is implemented directly in `Core/Base/`. Can migrate to R3 if project complexity increases.

```csharp
public class ReactiveProperty<T> : IDisposable
{
    private T value;
    public event Action<T> ValueChanged;

    public T Value
    {
        get => value;
        set
        {
            if (!EqualityComparer<T>.Default.Equals(this.value, value))
            {
                this.value = value;
                ValueChanged?.Invoke(value);
            }
        }
    }

    public ReactiveProperty(T initialValue = default) => this.value = initialValue;
    public void Dispose() => ValueChanged = null;
}
```

#### View Controller Example

```csharp
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace FS1.Views.Inventory
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class InventoryView : MonoBehaviour
    {
        private InventoryViewModel viewModel;
        private Label goldLabel;
        private ListView itemList;
        private Button closeButton;

        private void Awake()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            goldLabel = root.Q<Label>("inventory__gold-label");
            itemList = root.Q<ListView>("inventory__item-list");
            closeButton = root.Q<Button>("inventory__close-button");

            viewModel.Gold.ValueChanged += OnGoldChanged;
            viewModel.Items.ValueChanged += OnItemsChanged;
            closeButton.clicked += viewModel.OnCloseRequested;
        }

        private void OnDestroy()
        {
            viewModel.Gold.ValueChanged -= OnGoldChanged;
            viewModel.Items.ValueChanged -= OnItemsChanged;
            closeButton.clicked -= viewModel.OnCloseRequested;
            viewModel?.Dispose();
        }

        private void OnGoldChanged(long gold) => goldLabel.text = gold.ToString();

        private void OnItemsChanged(List<ItemModel> items) => itemList.itemsSource = items;
    }
}
```

#### ViewModel Example

```csharp
using System.Threading.Tasks;
using FS1.Core.Base;
using FS1.Models;
using FS1.Network;

namespace FS1.ViewModels.Inventory
{
    public sealed class InventoryViewModel : ViewModelBase
    {
        private readonly AccountStore accountStore;

        public ReactiveProperty<long> Gold { get; } = new(0L);

        public InventoryViewModel(AccountStore accountStore)
        {
            this.accountStore = accountStore;
        }

        public override async Task InitializeAsync(object parameter = null)
        {
            var result = await ClientNetwork.Instance.ReqInventoryStatus();
            if (result.IsSuccess)
            {
                Gold.Value = result.Data.Gold;
            }
        }

        public override void Dispose()
        {
            Gold.Dispose();
        }
    }
}
```

### C. Model & Services

#### Network (ClientNetwork)

`ClientNetwork` is a MonoBehaviour singleton. Access via `ClientNetwork.Instance`. Handles all server communication via HTTP POST + JSON, session management, and event publishing.

```csharp
var result = await ClientNetwork.Instance.ReqDevLogin(account, password);
if (result.IsSuccess) { /* result.Data */ }
```

Responses are published via `NetworkEventBus` for Store subscriptions. See `Network/NETWORK_API_GUIDE.md` for the full request/response pattern.

#### CMS Provider (Static Data)

`CmsProvider` wraps `CmsManager` static calls via `ICmsProvider`. Never modify auto-generated table files.

```csharp
public class CmsProvider : ICmsProvider
{
    public CmsItemRow GetItem(ItemNo no) => CmsManager.GetItem(no);
}
```

#### Domain Model

Combines server API DTOs (from `*_gen.cs`) with CMS static data. Use type-safe IDs (`ItemNo`, `FacilityNo`, etc.) as-is.

---

## 4. UI Framework Strategy

| UI Type | Framework | Examples |
|---------|-----------|---------|
| Screen UI (menus, inventory, shop) | **UI Toolkit** | Hero details, inventory, mailbox |
| Popup/Modal | **UI Toolkit** | Confirmation dialog, reward display |
| World Space UI | **UGUI** | Damage text, health bar, minimap |
| Complex animation UI | **UGUI or custom** | Gacha animation, card flip |

**Rule**: UI Toolkit is the default. Use UGUI only for world-space or heavy animation cases.

---

## 5. Resolution & Screen Setup

### Target Resolution
- **Reference Resolution**: 1920 × 1080 (16:9, Landscape)
- **Orientation**: Auto Rotation (Landscape Left + Right only; Portrait disabled)

### PanelSettings (UI Toolkit)

| Property | Value |
|----------|-------|
| Scale Mode | Scale With Screen Size |
| Reference Resolution | 1920 × 1080 |
| Screen Match Mode | Match Width Or Height |
| Match | 0.5 |

Single shared `PanelSettings` asset across all UIDocuments unless a specific override is required.

### Multi-Aspect Ratio Support

| Aspect Ratio | Example | Notes |
|--------------|---------|-------|
| 16:9 | 1920×1080 | Primary target |
| 16:10 | 1920×1200 | Slight vertical gain |
| 21:9 | 2560×1080 | Ultra-wide, add side padding |
| 18:9 | 2160×1080 | Mobile landscape |

- Use `flex-grow`, `flex-shrink`, and `%`-based sizing for responsive layouts.
- Critical gameplay UI must be visible in all supported ratios.
- Test at minimum 16:9 and 21:9.

### Safe Area
- Account for notch/cutout devices.
- Apply safe area insets to the root VisualElement via C# on mobile platforms.

---

## 6. UXML & USS Guidelines

### UXML Structure

```xml
<ui:UXML xmlns:ui="UnityEngine.UIElements">
    <ui:Template name="list-item" src="Common/list-item.uxml" />

    <ui:VisualElement name="inventory" class="screen">
        <ui:VisualElement name="inventory__header" class="header">
            <ui:Label name="inventory__title" text="Inventory" class="header__title" />
            <ui:Label name="inventory__gold-label" class="header__currency" />
            <ui:Button name="inventory__close-button" class="button--icon button--close" />
        </ui:VisualElement>
        <ui:VisualElement name="inventory__content" class="content">
            <ui:ListView name="inventory__item-list" class="inventory__list" />
        </ui:VisualElement>
    </ui:VisualElement>
</ui:UXML>
```

### BEM Naming (UXML/USS)

```
block-name__element-name--modifier-name
```

| Component | Example |
|-----------|---------|
| Block | `inventory`, `login-form`, `hero-detail` |
| Element | `inventory__item-list`, `login-form__submit-button` |
| Modifier | `button--primary`, `card--selected`, `panel--hidden` |

- `name` attribute: used for C# `Q<>()` queries — use BEM `block__element`.
- `class` attribute: used for USS styling — use BEM with modifiers.
- Use semantic names: `button--confirm` not `button--green`.

### USS Conventions

```css
.inventory {
    flex-grow: 1;
    flex-direction: column;
}

.inventory__header {
    flex-direction: row;
    justify-content: space-between;
    height: 80px;
    padding: 16px 24px;
}

/* Shared in UI/Common/common.uss */
.screen {
    flex-grow: 1;
    width: 100%;
    height: 100%;
}

.hidden {
    display: none;
}
```

**USS Rules**:
- One `.uss` file per `.uxml` file (same name).
- Shared styles go in `UI/Common/common.uss`.
- Use `flex` layout as primary mechanism; avoid `position: absolute` except for popups/overlays.
- Use USS variables for theme values (colors, spacing, font sizes).
- Units: `px` for fixed sizes, `%` for responsive.

### USS Variables (Theming)

```css
/* UI/Common/common.uss */
:root {
    --color-primary: rgb(60, 120, 255);
    --color-secondary: rgb(255, 200, 0);
    --color-bg: rgb(20, 20, 30);
    --color-text: rgb(240, 240, 240);
    --color-text-dim: rgb(160, 160, 170);

    --font-size-s: 18px;
    --font-size-m: 24px;
    --font-size-l: 32px;
    --font-size-xl: 48px;

    --spacing-s: 8px;
    --spacing-m: 16px;
    --spacing-l: 24px;
    --spacing-xl: 32px;

    --radius-s: 4px;
    --radius-m: 8px;
    --radius-l: 16px;
}
```

### USS vs CSS Pitfalls (IMPORTANT)

- **Capsule/pill shape**: Do NOT use `border-radius: 9999px` — USS renders it as an ellipse. Use exact `border-radius: height/2` (e.g., `height: 72px` → `border-radius: 36px`).
- **No `linear-gradient()`**: USS does not support CSS gradients. Apply a `Texture2D` via `style.backgroundImage`.
- **Button defaults**: Unity `Button` has built-in `.unity-button` styles. Reset with `.parent .unity-button { border-width: 0; background-image: none; }`.
- **`gap` unreliable on `Button`**: Use `margin-left` on the child element instead of `gap` on the button.

---

## 7. Navigation

### Scene-Level Navigation
Scene flow: **Bootstrap → Login → Home ↔ Ocean**. Use `SceneManager.LoadScene()` for scene transitions.

### In-Scene HUD Management (HudManager)

Manages full-screen HUD transitions within a single scene.

```csharp
// Core/Navigation/HudManager.cs
public sealed class HudManager : MonoBehaviour
{
    public void SetRoot(HudViewBase root);           // called by root HUD on Start
    public void NavigateTo(HudViewBase target);      // push current, show target
    public bool GoBack();                            // pop stack, restore shortcut
    public bool HandleBackButton();                  // OnBackRequested first, then GoBack
    public void ForceCloseAll();                     // reset to root (session expiry etc.)
    public bool CanGoBack { get; }
}
```

All navigable HUD views extend `HudViewBase`:
- `OnEnterHud(object shortcut)` — restore state from shortcut (`null` = fresh entry)
- `OnLeaveHud()` — return shortcut for state preservation
- `OnBackRequested()` — return `true` to consume back event internally (e.g., close sub-panel)
- Visibility managed via `rootVisualElement.style.display` (not `SetActive`)

### Popup System (PopupManager)

```csharp
// Core/Popup/PopupManager.cs
public sealed class PopupManager : MonoBehaviour
{
    public void RegisterPopup(PopupViewBase popup);
    public void UnregisterPopup(PopupViewBase popup);
    public bool HandleBackButton();
    public void ForceCloseAll();
    public bool HasOpenPopups { get; }
}
```

All popup views extend `PopupViewBase`:
- UXML: root's first child is `<block>__backdrop` (click → close); backdrop's first child is `<block>__panel` (StopPropagation).
- `PopupViewBase` locates `root`/`backdrop`/`panel` lazily on the **first `OpenPopup()` call** (not in `Awake`) — UIDocument populates `rootVisualElement` in `OnEnable`, which runs after `Awake`.
- `OpenPopup()` — shows and registers. `RequestClose()` — closes and unregisters.
- `OpenPopupAsync()` — returns `Task<bool>` for confirmation dialogs. `SetResult(bool)` — resolves from within.

**Popup instantiation pattern**: popups are **prefabs**, instantiated lazily on first use and cached for reuse. Call `Instantiate(prefab)` with **no parent argument** (scene root). Parenting to another transform causes the UIDocument to get height=0 and become invisible.

```csharp
// In the caller (e.g. MainView):
[SerializeField] private MyPopupView myPopupViewPrefab;
private MyPopupView myPopupViewInstance;

private void OnSomethingClicked()
{
    if (myPopupViewInstance == null)
        myPopupViewInstance = Instantiate(myPopupViewPrefab); // no parent
    myPopupViewInstance.OpenPopup();
}
```

**USS requirement**: `.popup__backdrop` must use `position: absolute; left: 0; right: 0; top: 0; bottom: 0;` to fill screen.

#### Popup UXML Structure

```xml
<!-- backdrop is always the first child of the UXML root -->
<ui:VisualElement name="my-popup__backdrop" class="popup__backdrop">
    <!-- panel is always the first child of backdrop -->
    <ui:VisualElement name="my-popup__panel" class="my-popup__panel">
        ...
    </ui:VisualElement>
</ui:VisualElement>
```

### Back Button Priority (in MainView.Update)

```
1. PopupManager.HandleBackButton()   → close topmost popup
2. HudManager.HandleBackButton()     → OnBackRequested() then GoBack()
3. viewModel.ToggleMenu()            → default behavior
```

### Screen Transition Timing

| Transition | Duration |
|------------|----------|
| Screen push/pop | 0.25s – 0.35s |
| Popup open/close | 0.2s – 0.3s |
| Toast (fade in / hold / fade out) | 0.15s / 2s / 0.15s |

### Screen Transition via USS Classes

```css
.screen--entering {
    opacity: 0;
    translate: 50px 0;
    transition: opacity 0.3s ease-out, translate 0.3s ease-out;
}

.screen--visible {
    opacity: 1;
    translate: 0 0;
}

.screen--exiting {
    opacity: 0;
    translate: -50px 0;
    transition: opacity 0.2s ease-in, translate 0.2s ease-in;
}
```

---

## 8. UGUI (World Space UI)

### Canvas Setup
- **Render Mode**: World Space
- No CanvasScaler needed (world-space scaling is transform-based).

### Rules
- All text uses TextMeshPro (`TMP_Text`).
- Pool frequently spawned elements (damage numbers, floating text, health bars).
- Disable `Raycast Target` on non-interactive elements.
- Separate dynamic and static elements into different Canvases.
- Route through ViewModel when business logic is involved.

### Naming
- Prefab files: `PascalCase` (e.g., `DamageText.prefab`).
- Hierarchy prefix: `[World] DamageText`.

---

## 9. Global State Management

Stores are plain C# classes registered as VContainer singletons — not MonoBehaviours.

```csharp
// Models/AccountStore.cs
public class AccountStore
{
    public Login LoginData { get; private set; }
    public bool IsLoggedIn => LoginData != null;
    public AccountId AccountId => LoginData?.AccountId ?? default;
    public string Nickname => LoginData?.Nickname ?? "";

    public AccountStore(ClientNetwork clientNetwork)
    {
        clientNetwork.On<Login>(HandleLogin);
        clientNetwork.OnSessionExpired += HandleSessionExpired;
    }
}
```

Register in `ProjectLifetimeScope`:
```csharp
builder.Register<AccountStore>(Lifetime.Singleton);
```

---

## 10. Error Handling Strategy

```
Server response error → Branch by EErrorHandle:
  ├─ None:  Ignore (ViewModel handles directly)
  ├─ Toast: UI toast message (non-blocking)
  ├─ Close: Close current screen + display error
  └─ Login: Force navigate to LoginScene + reconnect

Network error → Separate handling:
  ├─ Timeout:     Show retry popup
  ├─ NoNetwork:   Offline notice + wait for reconnection
  └─ InvalidToken: Auto re-login flow
```

---

## 11. Scene Management Strategy

| Scene | Role |
|-------|------|
| Bootstrap | DI container init, CMS load, auth check |
| Login | Authentication screen (ID/password, social login, etc.) |
| Home | Primary settlement scene. Main HUD (MainView + TopBarView) persists via DontDestroyOnLoad singleton across scene transitions. Shows ConstructButton + OceanButton; OceanButton transitions to OceanScene. |
| Ocean | World map naval scene. Shared HUD visible with HomeButton only (ConstructButton + OceanButton hidden); HomeButton returns to IslandScene. |

---

## 12. Performance Guidelines

### UI Toolkit
- Avoid deep nesting (> 5 VisualElement levels).
- Use `display: none` / `.hidden` class instead of removing/re-adding elements.
- Cache `Q<>()` references in `Awake()` — minimize runtime queries.
- Prefer USS transitions over C# tweens for opacity/translate/scale (GPU-accelerated).

### ListView Virtualization

```csharp
itemList.makeItem = () => itemTemplate.Instantiate();
itemList.bindItem = (element, index) =>
{
    var item = viewModel.Items.Value[index];
    element.Q<Label>("item__name").text = item.Name;
    element.Q<Label>("item__count").text = item.Count.ToString();
};
itemList.itemsSource = viewModel.Items.Value;
itemList.fixedItemHeight = 80;
itemList.selectionType = SelectionType.Single;
```

- Always set `fixedItemHeight` for consistent virtualization.
- Keep `makeItem` template simple (< 20 elements).
- Minimize allocations in `bindItem`.
- Test scroll performance with 500+ items.

### Sprite Atlas
- Group sprites by feature: target 1 atlas per major feature.
- Max atlas size: 2048 × 2048.

### UGUI World-Space
- Pool damage numbers, floating text, health bars.
- Disable `Raycast Target` on non-interactive elements.
- Separate dynamic and static elements into different Canvases.

---

## 13. Text & Localization

- Use Unity's dynamic SDF font rendering for CJK characters.
- Never hardcode display strings in UXML or C#.
- Keep text elements flexible in size (avoid fixed width on text).

---

## 14. View Mode Policy

**Active mode: TopDown (Rectangle grid, cellSize 1×1).** QuarterView is a frozen archive as of 2026-04-19.

- **TopDown** (Rectangle grid, `cellSize (1,1,0)`): **All new development targets this mode.**
- **QuarterView** (isometric diamond grid, 2:1 ratio): Frozen archive — lives under `*QV.cs` suffix + `MainSceneQV.unity`. Marked `[System.Obsolete]`. Do NOT extend.

### Rules
- New spawner/placement/collision systems: use `Grid.CellToWorld()` — never hardcode cell-to-world math.
- Tile coordinates are **rectangular** (x = right, y = up). `WorldToCell()` on the main game grid must return consistent X on horizontal movement.
- Sprites/art for facilities and characters target **top-down orthographic** composition.
- Any `Iso`/`iso` naming in non-QV code is a remnant and should be replaced with `Flat`/`Rect` equivalents.

---

## 15. Coding Rules for AI Agent

1. **Do not modify CMS static data**: Never modify auto-generated files (`Cms.cs`, `Const.cs`, `Enum.cs`). Access only via `ICmsProvider`.
2. **Dependency Rule**: View → ViewModel → Model (one-way). No reverse references. No direct inter-Service dependencies.
3. **Async**: Use `async Task` (standard C# — UniTask is not installed). Pass `CancellationToken` to cancel on screen exit.
4. **Network access**: ViewModels call `ClientNetwork.Instance` directly. Do NOT create `INetworkService` or `INavigationService` — these interfaces do not exist yet (see Section 19).
5. **Block-scoped namespaces only**: Unity targets C# 9 — never use file-scoped `namespace X;`.

---

## 16. Naming Reference

| Item | Convention | Example |
|------|-----------|---------|
| ViewModel class | `{Feature}ViewModel` | `InventoryViewModel` |
| View Controller class | `{Feature}View` | `InventoryView` |
| UXML file | `{feature}-view.uxml` (kebab-case) | `inventory-view.uxml` |
| USS file | `{feature}-view.uss` (kebab-case) | `inventory-view.uss` |
| UXML element name | BEM `block__element` | `inventory__item-list` |
| USS class | BEM with modifiers | `.inventory__item--selected` |
| UGUI prefab | PascalCase | `DamageText.prefab` |

---

## 17. Step-by-Step Implementation Pipeline

| Step | Content | Details |
|------|---------|---------|
| **0** | Infrastructure setup | VContainer install, ReactiveProperty, ViewModelBase, ProjectLifetimeScope, folder structure |
| **1** | Data layer | Verify API DTOs (use existing auto-generated), add Stores to `Models/`, register in LifetimeScope |
| **2** | ViewModel | Inject Stores via constructor; `ClientNetwork.Instance` for network calls; ReactiveProperty state; events for View |
| **3** | View layer | UXML structure, USS styling |
| **4** | View Controller + binding | Load UXML, query elements in `Awake()`, subscribe to ReactiveProperty, unbind in `OnDestroy()` |
| **5** | Navigation | Scene-to-scene via SceneManager; in-scene HUD via HudManager + HudViewBase; popups via PopupManager + PopupViewBase |
| **6** | Integration testing | E2E flow, error scenarios, editor smoke test |

---

## 18. New UI Feature Checklist

- [ ] Determine framework: UI Toolkit (default) or UGUI (world-space only)
- [ ] Create UXML under `UI/{Feature}/`
- [ ] Create matching USS file (same name)
- [ ] Create ViewModel under `ViewModels/{Feature}/` (pure C#, no UI deps)
- [ ] Create View Controller under `Views/{Feature}/` (MonoBehaviour + UIDocument)
- [ ] Register ViewModel in VContainer scope
- [ ] Bind in `Awake()`, unbind in `OnDestroy()`
- [ ] Use BEM naming for all UXML names and USS classes
- [ ] Use localization keys for all display text
- [ ] Test at 16:9 and 21:9 aspect ratios
- [ ] Verify ListView virtualization if using lists (500+ item test)

---

## 19. How to Verify UI Toolkit Elements via Unity-CLI

`unity-cli screenshot` captures camera output only — UI Toolkit is a separate overlay and **never appears in screenshots**.

Use `unity-cli exec` to query element properties (requires Play mode):

```bash
unity-cli exec --usings "UnityEngine.UIElements" "
var root = GameObject.Find(\"UI\").GetComponent<UIDocument>().rootVisualElement;
var btn = root.Q<Button>(\"main-hud__menu-button\");
var icon = root.Q<VisualElement>(\"main-hud__menu-icon\");
return $\"btn: {btn?.resolvedStyle.width}x{btn?.resolvedStyle.height} pos({btn?.worldBound.x},{btn?.worldBound.y}) bg=rgba({btn?.resolvedStyle.backgroundColor.r},{btn?.resolvedStyle.backgroundColor.g},{btn?.resolvedStyle.backgroundColor.b},{btn?.resolvedStyle.backgroundColor.a}) iconLoaded={icon?.resolvedStyle.backgroundImage.texture != null}\";
"
```

Verify via `resolvedStyle`: position, size, background-color, background-image, opacity, display, visibility.

---

## 20. Future Architecture Evolutions

### Service Layer (`Services/`)

**When to add**: ViewModel unit tests need to mock network calls, or a second transport is added.

**What**: `INetworkService` (wraps ClientNetwork), `INavigationService`, `Services/Resource/`. Note: `ICmsProvider` already exists.

**Why not now**: Only a few ViewModels exist. `ClientNetwork.Instance` is simple and sufficient.

### Result\<T\> Error Pattern

**When to add**: Multiple API endpoints need consistent error handling with retry logic.

**Why not now**: Current `NetworkResponse<T>` with `IsSuccess`/`ErrorData` covers existing needs.

---

## 21. Shared UI Components (Common/)

Reusable UI components that appear across multiple scenes or HUDs live in the `Common/` layer.

### TopBarView — Currency Display (top-left)

Displays the three primary currencies (Gold, Gem, Labor) in the top-left corner of the screen.

| Layer | Path |
|-------|------|
| UXML | `UI/Common/top-bar.uxml` |
| USS | `UI/Common/top-bar.uss` |
| ViewModel | `ViewModels/Common/TopBarViewModel.cs` |
| View | `Views/Common/TopBarView.cs` |

**Scene setup** — add a dedicated GameObject (not a child of the main UI):

```
[TopBar GameObject]
  ├─ UIDocument  (visualTreeAsset: top-bar.uxml, panelSettings: DefaultPanelSettings, sortingOrder: 1)
  └─ TopBarView  (MonoBehaviour)
```

`sortingOrder: 1` places it above `MainView` (sortingOrder: 0) so the currencies render on top.

**Data update** — external systems write to `TopBarView.ViewModel`:

```csharp
topBarView.ViewModel.Gold.Value = "1,000";
topBarView.ViewModel.GemCount.Value = "50";
topBarView.ViewModel.Labor.Value = "3/10";
```

**Adding a new currency slot** — extend `top-bar.uxml` with a new `top-bar__res-cell` and add a matching `ReactiveProperty<string>` to `TopBarViewModel`.

**Do NOT** put currency labels back inside `main-view.uxml` or `MainViewModel`. TopBarView is the single owner.

---

## 22. CmsEx Rule — No Raw CMS Iteration

**Never call `CmsManager.GetAllXxxRows()` and iterate the result to find a row by a non-primary field.** Instead, add a derived `Dictionary` to `CmsEx.cs` and use that.

### Correct pattern

```csharp
// CmsEx.EnumTextByEnum is Dictionary<string, List<string>>
if (CmsEx.EnumTextByEnum.TryGetValue("EConstructCategory", out var texts))
{
    // use texts
}
```

### Wrong pattern (do not do this)

```csharp
// O(n) scan — forbidden
foreach (CmsEnumTextRow row in CmsManager.GetAllEnumTextRows())
{
    if (row.Enum == "EConstructCategory")
    {
        texts = row.Texts;
        break;
    }
}
```

### How to add a new derived container

1. Add a private backing field + public lazy property in `FS1/Assets/Scripts/Cms/CmsEx.cs`
2. Add a private `LoadXxx()` method that iterates the table once and builds the map
3. Call `LoadXxx()` from the property getter (lazy init) and reset the field in `Clear()`
4. Use the property at callsites — never `GetAllXxxRows()` for lookup
5. Add `CmsEx.Clear()` next to every `CmsManager.Clear()` callsite
