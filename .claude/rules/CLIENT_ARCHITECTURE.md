---
paths:
  - "**/*.cs"
  - "**/*.csx"
  - "**/*.uxml"
  - "**/*.uss"
---

# FS1 Client Architecture

## 1. Project Overview and Core Tech Stack

* **Engine & Language**: Unity 6 (C#)
* **Architecture Pattern**: MVVM (Model - View - ViewModel)
* **DI Container**: VContainer (codegen-based, high-performance, Unity 6 officially compatible)
* **UI Framework**: Unity UI Toolkit (UXML, USS) + UGUI (World Space UI)
* **Server Communication**: HTTP/REST-based API communication
* **Async Processing**: UniTask (async/await-based)
* **Static Data (Design Data)**: Pipeline (CMS) that auto-generates from Excel → C# code (`FS1.Cms` namespace)
* **Design/Domain Knowledge**: Reference design docs provided via NotebookLM

## 2. Project Folder Structure

```
Assets/Scripts/
├── Core/                    # Core infrastructure
│   ├── DI/                  # VContainer LifetimeScope (ProjectLifetimeScope)
│   ├── Base/                # ViewModelBase, ReactiveProperty<T>
│   └── Utility/             # Helper classes (PlaceholderSprites, etc.)
├── Models/                  # Stores (AccountStore, etc.) — server data persistence via DI
├── ViewModels/              # Per-screen ViewModel
├── Views/                   # View Controller (MonoBehaviour)
├── UI/                      # UXML, USS files
├── Game/                    # Gameplay systems (World, Player, Camera, Debug)
├── Cms/                     # Design data (Excel → auto-generated tables + manual CmsProvider)
├── Network/                 # Server communication (ClientNetwork, HTTP transport, protocol DTOs)
├── Test/                    # Integration and unit tests
└── Editor/                  # Editor-only tools and importers
```

## 3. Architecture Details (MVVM-Based)

The system follows a strict MVVM pattern to reduce coupling and increase testability.

### A. View (UI Toolkit + UGUI)

* **Role**: Visually displays data to users and receives input. Never contains business logic.
* **Components**:
    * `UXML` (layout structure) and `USS` (styling) — Screen UI for menus, inventory, shop, etc.
    * `UGUI` — World space UI for damage text, health bars, minimap, etc.
    * `View Controller (MonoBehaviour)`: Queries UXML elements (VisualElement), subscribes to ViewModel state change events to update the screen, and forwards UI events to ViewModel Commands (or methods).
    * For full-screen in-scene HUD views, extend `HudViewBase` (see Section 4) so they plug into `HudManager` (stack + shortcut state caching) instead of using `SceneManager`.

### B. ViewModel

* **Role**: Manages View state and acts as a mediator between Model and View.
* **Characteristics**:
    * Written as **pure C# classes** with no UI Toolkit dependencies.
    * Inherits `ViewModelBase` for lifecycle management.
    * Provides data for View display via `ReactiveProperty<T>`.
    * Delegates API calls to Services for handling user actions from View.

#### ViewModel Lifecycle

```csharp
public abstract class ViewModelBase : IDisposable
{
    // Called on screen entry with parameters
    public virtual Task InitializeAsync(object parameter = null) => Task.CompletedTask;

    // Called when screen becomes visible (including tab switches, back navigation)
    public virtual void OnAppearing() { }

    // Called when screen becomes hidden
    public virtual void OnDisappearing() { }

    // Called on ViewModel destruction (unsubscribe events)
    public virtual void Dispose() { }
}
```

#### Data Binding (ReactiveProperty)

A lightweight ReactiveProperty is implemented directly. Can migrate to R3 as project complexity increases.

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

### C. Model & Services

* **Role**: Handles core business logic, state, and data access.

#### Network (ClientNetwork)

`ClientNetwork` is a MonoBehaviour singleton registered into VContainer. It handles all server communication via HTTP POST + JSON, session management, and event publishing.

```csharp
// ViewModel calls ClientNetwork directly (injected via VContainer)
var result = await clientNetwork.ReqDevLogin(account, password);
if (result.IsSuccess) { /* result.Data */ }
```

Responses are published via `NetworkEventBus` for Store subscriptions. See `Network/NETWORK_API_GUIDE.md` for the full request/response pattern.

#### CMS Provider (Static Data)

`CmsProvider` wraps `CmsManager` static calls. Auto-generated table files are not modified.

```csharp
public class CmsProvider : ICmsProvider
{
    public CmsItemRow GetItem(ItemNo no) => CmsManager.GetItem(no);
}
```

#### Domain Model

Combines server API dynamic data (DTOs from `*_gen.cs`) with CMS static data. Leverages existing Type-safe IDs (`ItemNo`, `FacilityNo`, etc.) as-is.

## 4. UI Interface

### Scene-level Navigation
Currently uses direct `SceneManager.LoadScene()` calls for scene transitions.
Scene flow: Bootstrap → Login → Main.

### In-Scene HUD Management (HudManager)

Manages full-screen HUD view transitions within a single scene.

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

All HUD views that can be navigated to/from extend `HudViewBase`:
- `OnEnterHud(object shortcut)` — restore state from shortcut (null = fresh entry)
- `OnLeaveHud()` — return shortcut for state preservation
- `OnBackRequested()` — return true to consume back event internally (e.g. close sub-panel)

### Popup System (PopupManager)

Manages overlay popups with a stack-based back system.

```csharp
// Core/Popup/PopupManager.cs
public sealed class PopupManager : MonoBehaviour
{
    public void RegisterPopup(PopupViewBase popup);
    public void UnregisterPopup(PopupViewBase popup);
    public bool HandleBackButton();     // closes topmost popup
    public void ForceCloseAll();        // closes all (session expiry etc.)
    public bool HasOpenPopups { get; }
}
```

All popup views extend `PopupViewBase`:
- UXML: first child of root is `<block>__backdrop` (click → close), first child of backdrop is `<block>__panel` (StopPropagation)
- `OpenPopup()` — shows and registers
- `RequestClose()` — closes and unregisters
- `OpenPopupAsync()` — returns `Task<bool>` for confirmation dialogs
- `SetResult(bool)` — resolve the task from within the popup

### Back Button Priority (in MainView.Update)
```
1. PopupManager.HandleBackButton()      → close topmost popup
2. HudManager.HandleBackButton() → OnBackRequested() then GoBack()
3. viewModel.ToggleMenu()               → default behavior
```

## 5. Global State Management

Manages shared state across multiple screens via VContainer DI. Stores are plain C# classes registered as singletons — not MonoBehaviours.

```csharp
// Models/AccountStore.cs — holds login data, injected via VContainer
public class AccountStore
{
    public Login LoginData { get; private set; }
    public bool IsLoggedIn => LoginData != null;
    public AccountId AccountId => LoginData?.AccountId ?? default;
    public UserId UserId => LoginData?.UserId ?? default;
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

## 6. Error Handling Strategy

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

## 7. UI Toolkit + UGUI Mixed Strategy

| UI Type | Framework | Examples |
|---------|-----------|---------|
| Screen UI (menus, inventory, shop) | UI Toolkit | Hero details, inventory, mailbox |
| Popup/Modal | UI Toolkit | Confirmation dialog, reward display |
| World Space UI | UGUI | Damage text, health bar, minimap |
| Complex animation UI | UGUI or custom | Gacha animation, card flip |

**UI Toolkit Notes:**
* ListView virtualization performance testing required (inventory, shop, etc. with many items)
* USS is a CSS subset — diagonal layouts, circular menus, etc. require custom VisualElement
* CJK font rendering and dynamic SDF font support verification needed

## 8. Scene Management Strategy

| Scene | Role |
|-------|------|
| Bootstrap | DI container initialization, CMS load, authentication check |
| Login | Authentication screen (ID/password, social login, etc.) |
| Main | Main gameplay scene. All UI is overlaid on the game world (Additive loading for UI layer separation). No separate lobby screen exists; the game world itself is the main hub. |

## 9. Coding Rules for Agent AI

1. **Do not modify static data (CMS)**: Never arbitrarily modify or regenerate auto-generated files like `Cms.cs`, `Const.cs`, `Enum.cs`. Access data only through `ICmsProvider`.
2. **Dependency separation (Dependency Rule)**: View → ViewModel → Service/Model (unidirectional). No reverse references. No direct inter-Service dependencies.
3. **Async processing**: Network Service and ViewModel API call methods use `async Task` or `UniTask`. Pass `CancellationToken` to cancel requests on screen exit.
4. **Extended naming rules**:
    * ViewModel: `{Feature}ViewModel` (e.g., `InventoryViewModel`)
    * View Controller: `{Feature}View` (e.g., `InventoryView`)
    * Service interface: `I{Name}Service` (e.g., `INetworkService`)
    * UXML: `{feature}-view.uxml` (kebab-case)
    * USS: `{feature}-view.uss` (kebab-case)

## 10. Step-by-Step Implementation Pipeline

| Step | Content | Details |
|------|---------|---------|
| **0** | **Infrastructure setup** | VContainer installation, ReactiveProperty, ViewModelBase, ProjectLifetimeScope, folder structure |
| **1** | Data layer definition | Verify API DTOs (use existing auto-generated), add Stores to Models/, register in LifetimeScope |
| **2** | ViewModel implementation | Inject Stores/ClientNetwork via constructor, state properties (ReactiveProperty), event definitions for View |
| **3** | View layer implementation | UXML structure creation and USS styling |
| **4** | View Controller implementation and binding | UXML loading, VisualElement queries, ViewModel event subscription and connection |
| **5** | Navigation connection | Scene-to-scene via SceneManager; in-scene HUD navigation via `HudManager` (`Core/Navigation/`) + `HudViewBase` (shortcut state caching, back stack); popups via `PopupManager` (`Core/Popup/`) + `PopupViewBase` |
| **6** | Integration testing | E2E flow verification, error scenario testing, editor smoke test |

## 11. Future Architecture Evolutions

### Services Layer (`Services/`)

**When:** ViewModel unit tests need to mock network calls, or a second transport is added.

**What:** `Services/Network/INetworkService`, `Services/Cms/ICmsProvider`, `Services/Resource/`

**Why not now:** Only 2 ViewModels exist. ClientNetwork is already injectable via VContainer.

### Result\<T\> Error Pattern

**When:** Multiple API endpoints need consistent error handling with retry logic.

**Why not now:** Current `NetworkResponse<T>` with `IsSuccess`/`ErrorData` covers existing needs.

## 12. View Mode Policy

The client supports two view modes (`GameConfig.ViewMode`): `TopDown` and `QuarterView`.

- **TopDown**: kept working for now; no regressions allowed.
- **QuarterView** (isometric diamond grid, 2:1 ratio): **all new development going forward targets this mode as the primary view**.

### Rules

- When adding a new spawner/placement/collision system, use `Grid.CellToWorld()` — never hardcoded cell-to-world math.
- When adding input handling that depends on direction, align with isometric grid axes (see `PlayerController.ApplyViewRemapping`), not 45° screen diagonals.
- Sprites/art for facilities and characters should target isometric (quarter-view) composition.
- `TopDown` support is maintenance only — fix regressions if they appear, but do not add new TopDown-exclusive features.
