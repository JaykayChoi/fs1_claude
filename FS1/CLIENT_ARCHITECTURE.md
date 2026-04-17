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
* **Components**:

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

## 4. Navigation

Currently uses direct `SceneManager.LoadScene()` calls for scene transitions. See Section 11 for the planned `INavigationService` abstraction.

```csharp
// Current pattern — direct scene loading
SceneManager.LoadScene("MainScene");
```

**Scene Types:**
* **Scene**: Full scene transition (Bootstrap → Login → Main)
* **Popup/Modal**: Not yet implemented (planned)
* **Toast**: Not yet implemented (planned)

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

Future stores (e.g., `ItemStore`, `PlayerStore`) follow the same pattern: constructor-injected, registered as singletons.

## 6. Error Handling Strategy

Leverages existing `EErrorCode` and `EErrorHandle`.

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
* Apply BEM naming (kebab-case) (see CSHARP_CONVENTION.md)

## 8. Scene Management Strategy

| Scene | Role |
|-------|------|
| Bootstrap | DI container initialization, CMS load, authentication check |
| Login | Authentication screen (ID/password, social login, etc.) |
| Main | Main gameplay scene. All UI is overlaid on the game world (Additive loading for UI layer separation). No separate lobby screen exists; the game world itself is the main hub. |

## 9. Coding Rules for Agent AI

1. **Do not modify static data (CMS)**: Never arbitrarily modify or regenerate auto-generated files like `Cms.cs`, `Const.cs`, `Enum.cs`. Access data only through `ICmsProvider`.
2. **Dependency separation (Dependency Rule)**: View → ViewModel → Service/Model (unidirectional). No reverse references. No direct inter-Service dependencies.
3. **Code Convention**: Refer to `FS1/CSHARP_CONVENTION.md` for consistent coding style.
4. **Async processing**: Network Service and ViewModel API call methods use `async Task` or `UniTask`. Pass `CancellationToken` to cancel requests on screen exit.
5. **Extended naming rules**:
    * ViewModel: `{Feature}ViewModel` (e.g., `InventoryViewModel`)
    * View Controller: `{Feature}View` (e.g., `InventoryView`)
    * Service interface: `I{Name}Service` (e.g., `INetworkService`)
    * UXML: `{feature}-view.uxml` (kebab-case)
    * USS: `{feature}-view.uss` (kebab-case)

## 10. Step-by-Step Implementation Pipeline

When implementing features, do not write everything at once. Follow this order for incremental implementation.

| Step | Content | Details |
|------|---------|---------|
| **0** | **Infrastructure setup** | VContainer installation, ReactiveProperty, ViewModelBase, ProjectLifetimeScope, folder structure |
| **1** | Data layer definition | Verify API DTOs (use existing auto-generated), add Stores to Models/, register in LifetimeScope |
| **2** | ViewModel implementation | Inject Stores/ClientNetwork via constructor, state properties (ReactiveProperty), event definitions for View |
| **3** | View layer implementation | UXML structure creation and USS styling |
| **4** | View Controller implementation and binding | UXML loading, VisualElement queries, ViewModel event subscription and connection |
| **5** | Navigation connection | Screen-to-screen navigation via SceneManager, parameter passing |
| **6** | Integration testing | E2E flow verification, error scenario testing, editor smoke test |

## 11. Future Architecture Evolutions

Structural changes to introduce when the project reaches specific complexity thresholds.

### Services Layer (`Services/`)

**When:** ViewModel unit tests need to mock network calls, or a second transport (e.g., WebSocket for real-time) is added alongside HTTP.

**What:** Create `Services/` folder with interface abstractions:
- `Services/Network/INetworkService` — wraps ClientNetwork behind an interface
- `Services/Cms/ICmsProvider` — already exists in Cms/, move here
- `Services/Resource/` — resource loading abstraction

**Why not now:** Only 2 ViewModels exist. ClientNetwork is already injectable via VContainer. The interface layer would only add pass-through wrappers with no practical benefit.

### Navigation Service (`Core/Navigation/`)

**When:** More than 3~4 screens exist, or screens need parameter passing, back-stack management, or modal/popup layering.

**What:** Create `INavigationService` with `NavigateToAsync<TViewModel>()`, `GoBackAsync()`, `ShowPopupAsync()`. Replace direct `SceneManager.LoadScene()` calls.

**Why not now:** Only 3 scenes (Bootstrap, Login, Main) with simple linear flow. Direct scene loading is sufficient.

### Result\<T\> Error Pattern

**When:** Multiple API endpoints need consistent error handling with retry logic, or ViewModels need to distinguish between network errors, auth errors, and business errors.

**What:** Replace raw `NetworkResponse<T>` with `Result<T>` that encapsulates success/failure with typed error categories.

**Why not now:** Current `NetworkResponse<T>` with `IsSuccess`/`ErrorData` covers existing needs. Only a few API calls exist.

## 12. View Mode Policy

The client supports two view modes (`GameConfig.ViewMode`): `TopDown` and `QuarterView`.

- **TopDown**: kept working for now; no regressions allowed.
- **QuarterView** (isometric diamond grid, 2:1 ratio): **all new development going forward targets this mode as the primary view**. New facilities, UI placement logic, input handling, and gameplay systems must be designed and tested against QuarterView first.

### Rules

- When adding a new spawner/placement/collision system, use `Grid.CellToWorld()` (grid-layout aware) — never hardcoded cell-to-world math.
- When adding input handling that depends on direction, align with isometric grid axes (see `PlayerController.ApplyViewRemapping`), not 45° screen diagonals.
- Sprites/art for facilities and characters should target isometric (quarter-view) composition. Top-down-only art is considered legacy.
- `TopDown` support is maintenance only — fix regressions if they appear, but do not add new TopDown-exclusive features.
