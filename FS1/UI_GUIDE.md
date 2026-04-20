# FS1 Client UI Development Guide

> Based on CLIENT_ARCHITECTURE.md. Read that document first for full context.

## 1. UI Flow Overview

### Core Flow
```
Login → Main(InGame)
```

- **Login**: Initial authentication screen
- **Main**: Primary gameplay screen (always present after login)
- **Main UI flow** (menus, features, etc.): TBD — will be defined as design progresses

### Build Targets
- **Mobile** (primary)
- **PC** (Steam)
- No web build

---

## 2. Resolution & Screen Setup

### Target Resolution
- **Reference Resolution**: 1920 x 1080 (16:9, Landscape)
- **Orientation**: Auto Rotation (Landscape Left + Landscape Right only, Portrait disabled)

### PanelSettings Configuration (UI Toolkit)
| Property | Value |
|----------|-------|
| Scale Mode | Scale With Screen Size |
| Reference Resolution | 1920 x 1080 |
| Screen Match Mode | Match Width Or Height |
| Match | 0.5 |

A single shared `PanelSettings` asset is used across all UIDocuments unless a specific override is needed.

### Multi-Aspect Ratio Support
| Aspect Ratio | Example | Notes |
|--------------|---------|-------|
| 16:9 | 1920x1080 | Primary target |
| 16:10 | 1920x1200 | Slight vertical gain |
| 21:9 | 2560x1080 | Ultra-wide, add side padding |
| 18:9 | 2160x1080 | Mobile landscape |

- Use `flex-grow`, `flex-shrink`, and percentage-based sizing in USS for responsive layouts
- Critical gameplay UI must be visible in all supported ratios
- Test at minimum 16:9 and 21:9

### Safe Area
- Account for notch/cutout devices
- Apply safe area insets to the root VisualElement via C# on mobile platforms

---

## 3. UI Framework Strategy

Per CLIENT_ARCHITECTURE.md Section 7:

| UI Type | Framework | Examples |
|---------|-----------|---------|
| Screen UI (menus, inventory, shop) | **UI Toolkit** | Hero details, inventory, mailbox |
| Popup/Modal | **UI Toolkit** | Confirmation dialog, reward display |
| World Space UI | **UGUI** | Damage text, health bar, minimap |
| Complex animation UI | **UGUI or custom** | Gacha animation, card flip |

**Rule**: UI Toolkit is the default. Use UGUI only for world-space or heavy animation cases.

---

## 4. Folder Structure

Follows CLIENT_ARCHITECTURE.md Section 2:

```
Assets/Scripts/
├── ViewModels/              # Per-screen ViewModel (pure C#)
│   ├── Login/
│   └── Main/
├── Views/                   # View Controllers (MonoBehaviour)
│   ├── Login/
│   └── Main/
└── UI/                      # UXML + USS files
    ├── Login/
    │   ├── login-view.uxml
    │   └── login-view.uss
    ├── Main/
    │   ├── main-view.uxml
    │   └── main-view.uss
    └── Common/              # Shared components (buttons, cards, bars)
        ├── common.uss       # Global shared styles
        ├── popup-base.uxml
        └── list-item.uxml

Assets/
├── Prefabs/
│   └── UI/
│       └── WorldSpace/      # UGUI prefabs (damage text, health bar)
└── Resources/
    └── Art/
        └── UI/
            ├── Backgrounds/     # Background images (loaded via Resources.Load)
            ├── Icons/           # Icon images (social login, header icons)
            ├── Sprites/         # Sprite atlases
            └── Fonts/           # Font assets
```

---

## 5. Namespace Convention

```csharp
namespace FS1.UI              // UXML/USS related utilities
namespace FS1.ViewModels       // All ViewModels
namespace FS1.Views            // All View Controllers
namespace FS1.Views.Login      // Login views
namespace FS1.Views.Main     // Main views
namespace FS1.ViewModels.Login // Login view models
namespace FS1.ViewModels.Main // Main view models
```

---

## 6. MVVM Binding Pattern

### View → ViewModel Flow (Architecture Section 3)

```
View (UXML + View Controller)
  │  subscribes to ReactiveProperty changes
  │  forwards UI events to ViewModel methods
  ▼
ViewModel (pure C#)
  │  calls Services, updates ReactiveProperty<T>
  ▼
Service / Model
```

**Dependency direction is strictly one-way**: View → ViewModel → Service/Model. No reverse references.

### View Controller Example

```csharp
using UnityEngine;
using UnityEngine.UIElements;

namespace FS1.Views.Inventory;

[RequireComponent(typeof(UIDocument))]
public sealed class InventoryView : MonoBehaviour
{
    private InventoryViewModel viewModel;
    private VisualElement root;

    // Element references
    private Label goldLabel;
    private ListView itemList;
    private Button closeButton;

    private void Awake()
    {
        root = GetComponent<UIDocument>().rootVisualElement;
        QueryElements();
        BindEvents();
    }

    private void OnDestroy()
    {
        UnbindEvents();
        viewModel?.Dispose();
    }

    private void QueryElements()
    {
        goldLabel = root.Q<Label>("inventory__gold-label");
        itemList = root.Q<ListView>("inventory__item-list");
        closeButton = root.Q<Button>("inventory__close-button");
    }

    private void BindEvents()
    {
        // ViewModel → View (data binding)
        viewModel.Gold.ValueChanged += OnGoldChanged;
        viewModel.Items.ValueChanged += OnItemsChanged;

        // View → ViewModel (user actions)
        closeButton.clicked += viewModel.OnCloseRequested;
    }

    private void UnbindEvents()
    {
        viewModel.Gold.ValueChanged -= OnGoldChanged;
        viewModel.Items.ValueChanged -= OnItemsChanged;
        closeButton.clicked -= viewModel.OnCloseRequested;
    }

    private void OnGoldChanged(long gold)
    {
        goldLabel.text = gold.ToString("N0");
    }

    private void OnItemsChanged(List<ItemModel> items)
    {
        // Rebuild ListView data source
    }
}
```

### ViewModel Example

```csharp
namespace FS1.ViewModels.Inventory;

public sealed class InventoryViewModel : ViewModelBase
{
    private readonly INetworkService networkService;
    private readonly ICmsProvider cmsProvider;
    private readonly INavigationService navigationService;

    public ReactiveProperty<long> Gold { get; } = new();
    public ReactiveProperty<List<ItemModel>> Items { get; } = new();

    public InventoryViewModel(
        INetworkService networkService,
        ICmsProvider cmsProvider,
        INavigationService navigationService)
    {
        this.networkService = networkService;
        this.cmsProvider = cmsProvider;
        this.navigationService = navigationService;
    }

    public override async Task InitializeAsync(object parameter = null)
    {
        var result = await networkService.RequestAsync<InventoryResponse>(
            new InventoryRequest());

        if (result.IsSuccess)
        {
            Gold.Value = result.Value.Gold;
            Items.Value = result.Value.Items
                .Select(dto => new ItemModel(dto, cmsProvider))
                .ToList();
        }
    }

    public void OnCloseRequested()
    {
        navigationService.GoBackAsync();
    }

    public override void Dispose()
    {
        Gold.Dispose();
        Items.Dispose();
    }
}
```

---

## 7. UXML & USS Guidelines

### UXML Structure

```xml
<ui:UXML xmlns:ui="UnityEngine.UIElements">
    <ui:Template name="list-item" src="Common/list-item.uxml" />

    <ui:VisualElement name="inventory" class="screen">
        <!-- Header -->
        <ui:VisualElement name="inventory__header" class="header">
            <ui:Label name="inventory__title" text="Inventory" class="header__title" />
            <ui:Label name="inventory__gold-label" class="header__currency" />
            <ui:Button name="inventory__close-button" class="button--icon button--close" />
        </ui:VisualElement>

        <!-- Content -->
        <ui:VisualElement name="inventory__content" class="content">
            <ui:ListView name="inventory__item-list" class="inventory__list" />
        </ui:VisualElement>
    </ui:VisualElement>
</ui:UXML>
```

### BEM Naming (per CSHARP_CONVENTION.md)

```
block-name__element-name--modifier-name
```

| Component | Example |
|-----------|---------|
| Block | `inventory`, `login-form`, `hero-detail` |
| Element | `inventory__item-list`, `login-form__submit-button` |
| Modifier | `button--primary`, `card--selected`, `panel--hidden` |

- `name` attribute: used for C# `Q<>()` queries — use BEM block__element
- `class` attribute: used for USS styling — use BEM with modifiers
- Use semantic names: `button--confirm` not `button--green`

### USS Conventions

```css
/* File: inventory-view.uss */

/* Block */
.inventory {
    flex-grow: 1;
    flex-direction: column;
}

/* Element */
.inventory__header {
    flex-direction: row;
    justify-content: space-between;
    height: 80px;
    padding: 16px 24px;
}

.inventory__list {
    flex-grow: 1;
}

/* Modifier */
.inventory__item--selected {
    border-color: rgb(255, 200, 0);
    border-width: 2px;
}

/* Shared utility classes in common.uss */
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
- One `.uss` file per `.uxml` file (same name)
- Shared styles go in `Common/common.uss`
- Use `flex` layout as primary layout mechanism
- Avoid absolute positioning; prefer flex-based layouts
- Use USS variables for theme values (colors, spacing, font sizes)
- Unit: `px` for fixed sizes, `%` for responsive sizes

**USS vs CSS Differences** (important pitfalls):
- **Capsule/pill shape**: Do NOT use `border-radius: 9999px`. Unlike CSS (which clamps to `height/2`), Unity USS renders it as an ellipse. Always use exact `border-radius: height/2` (e.g., `height: 72px` → `border-radius: 36px`)
- **No `linear-gradient()`**: USS does not support CSS gradients. Use a `Texture2D` created in C# and apply via `style.backgroundImage`
- **Button defaults**: Unity `Button` has built-in `.unity-button` styles (border, background-image). Override with `.parent .unity-button { border-width: 0; background-image: none; }` to reset
- **`gap` unreliable on `Button` elements**: `gap` on a flex `Button` container may not apply correctly between its children. Use `margin-left` on the child element instead:
  ```css
  /* Avoid: gap on Button parent */
  .my-button { gap: 14px; }

  /* Prefer: margin on child */
  .my-button__text-area { margin-left: 14px; }
  ```

### USS Variables (Theming)

```css
/* Common/common.uss */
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

---

## 8. UGUI (World Space UI Only)

For cases where UGUI is required (world-space, complex animation):

### Canvas Setup
- **Render Mode**: World Space
- Attach to relevant camera or parent transform
- No CanvasScaler needed (world-space scaling is transform-based)

### Naming
- Prefab files: `PascalCase` (e.g., `DamageText.prefab`, `HealthBar.prefab`)
- Hierarchy prefix: `[World] DamageText`

### Rules
- All text uses TextMeshPro (`TMP_Text`)
- Pool frequently spawned elements (damage numbers, floating text)
- UGUI world-space UI should NOT contain business logic — still route through ViewModel when applicable

---

## 9. Navigation & Screen Transitions

Per CLIENT_ARCHITECTURE.md Section 4:

### Screen Types
| Type | Behavior | Example |
|------|----------|---------|
| Screen | Full transition, Push/Pop stack | Main → Inventory |
| Popup/Modal | Overlay on current screen | Confirm dialog, reward |
| Toast | Non-blocking, auto-dismiss | "Item acquired!" |

### Navigation in ViewModel

```csharp
// Navigate to another screen
await navigationService.NavigateToAsync<ShopViewModel>(shopCategory);

// Go back
await navigationService.GoBackAsync();

// Show popup
await navigationService.ShowPopupAsync<ConfirmViewModel>(confirmData);
```

### Screen Transition Timing
- Screen push/pop: 0.25s ~ 0.35s
- Popup open/close: 0.2s ~ 0.3s
- Toast show: 0.15s fade in, 2s hold, 0.15s fade out

### Transition via USS Classes

```css
/* Apply/remove via C# to trigger transitions */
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

## 10. ListView & Virtualization

UI Toolkit `ListView` supports virtualization natively for large lists (inventory, shop).

### Setup

```csharp
private void SetupItemList()
{
    itemList.makeItem = () =>
    {
        var template = itemTemplate.Instantiate();
        return template;
    };

    itemList.bindItem = (element, index) =>
    {
        var item = viewModel.Items.Value[index];
        element.Q<Label>("item__name").text = item.Name;
        element.Q<Label>("item__count").text = item.Count.ToString();
    };

    itemList.itemsSource = viewModel.Items.Value;
    itemList.fixedItemHeight = 80;
    itemList.selectionType = SelectionType.Single;
}
```

### Performance Notes
- Always set `fixedItemHeight` for consistent virtualization
- Keep `makeItem` template simple (< 20 elements)
- Minimize allocations in `bindItem`
- Test with 500+ items to verify scroll performance

---

## 11. Text & Localization

### Font Strategy
- Use Unity's dynamic SDF font rendering for CJK characters
- Define font assets as USS custom properties or load via PanelSettings
- Verify CJK rendering quality early (Architecture Section 7 note)

### Localization-Ready
- Never hardcode display strings in UXML or C#
- Use string keys mapped to a localization system
- Keep text elements flexible in size (avoid fixed width on text)

---

## 12. Performance Guidelines

### UI Toolkit Specific
- Avoid deep nesting (> 5 levels of VisualElement)
- Use `display: none` (USS `.hidden` class) instead of removing/re-adding elements
- Minimize `Q<>()` calls at runtime — cache references in `Awake()`
- USS transitions are GPU-accelerated: prefer USS transitions over C# tweens for opacity/translate/scale

### Sprite Atlas
- Group sprites by feature into atlases
- Target: 1 atlas per major feature (Inventory atlas, Shop atlas, etc.)
- Keep atlas size at 2048x2048 or smaller

### UGUI World-Space Specific
- Pool damage numbers, floating text, and health bars
- Disable `Raycast Target` on non-interactive elements
- Separate dynamic and static elements into different Canvases

---

## 13. Naming Reference (Quick Lookup)

| Item | Convention | Example |
|------|-----------|---------|
| ViewModel class | `{Feature}ViewModel` | `InventoryViewModel` |
| View Controller class | `{Feature}View` | `InventoryView` |
| Service interface | `I{Name}Service` | `INetworkService` |
| UXML file | `{feature}-view.uxml` (kebab-case) | `inventory-view.uxml` |
| USS file | `{feature}-view.uss` (kebab-case) | `inventory-view.uss` |
| UXML element name | BEM block__element | `inventory__item-list` |
| USS class | BEM with modifiers | `.inventory__item--selected` |
| UGUI prefab | PascalCase | `DamageText.prefab` |

---

## 14. Checklist for New UI Feature

- [ ] Determine framework: UI Toolkit (default) or UGUI (world-space only)
- [ ] Create UXML under `Scripts/UI/{Feature}/`
- [ ] Create matching USS file (same name)
- [ ] Create ViewModel under `ViewModels/{Feature}/` (pure C#, no UI deps)
- [ ] Create View Controller under `Views/{Feature}/` (MonoBehaviour + UIDocument)
- [ ] Register ViewModel in VContainer scope
- [ ] Wire ReactiveProperty subscriptions (bind in Awake, unbind in OnDestroy)
- [ ] Add navigation route in INavigationService
- [ ] Use BEM naming for all UXML names and USS classes
- [ ] Use localization keys for all display text
- [ ] Test at 16:9 and 21:9 aspect ratios
- [ ] Verify ListView virtualization if using lists (500+ item test)

---

## 15. How to Verify UI Toolkit Elements via Unity-CLI

`unity-cli screenshot` uses `camera.Render()` → RenderTexture → ReadPixels. This captures **camera output only**. UI Toolkit renders as a separate overlay after the camera pass, so it is **never included**.

### How to Verify UI Toolkit Elements

Use `unity-cli exec` to query element properties directly (requires Play mode):

```bash
# Element position, size, background
unity-cli exec --usings "UnityEngine.UIElements" "
var root = GameObject.Find(\"UI\").GetComponent<UIDocument>().rootVisualElement;
var btn = root.Q<Button>(\"main-hud__menu-button\");
var icon = root.Q<VisualElement>(\"main-hud__menu-icon\");
return $\"btn: {btn?.resolvedStyle.width}x{btn?.resolvedStyle.height} pos({btn?.worldBound.x},{btn?.worldBound.y}) bg=rgba({btn?.resolvedStyle.backgroundColor.r},{btn?.resolvedStyle.backgroundColor.g},{btn?.resolvedStyle.backgroundColor.b},{btn?.resolvedStyle.backgroundColor.a}) iconLoaded={icon?.resolvedStyle.backgroundImage.texture != null}\";
"
```

Check: position, size, background-color, background-image, opacity, display, visibility — all available via `resolvedStyle`.
