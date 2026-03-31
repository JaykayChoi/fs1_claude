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
│   ├── DI/                  # VContainer Lifetime Scope, Installer
│   ├── Navigation/          # INavigationService, screen transitions
│   ├── Base/                # ViewModelBase, ReactiveProperty<T>
│   └── State/               # Global state (SessionState, AppState)
├── Services/                # Service interfaces and implementations
│   ├── Network/             # INetworkService, HttpClient wrapper
│   ├── Cms/                 # ICmsProvider (CmsManager wrapper)
│   └── Resource/            # Resource loading abstraction
├── Models/                  # Domain Models (CMS + Server data combined)
├── ViewModels/              # Per-screen ViewModel
├── Views/                   # View Controller (MonoBehaviour)
├── UI/                      # UXML, USS files
├── Cms/                     # (Existing) Auto-generated - DO NOT MODIFY
└── Network/                 # (Existing) Auto-generated - DO NOT MODIFY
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

#### Network Service (HTTP/REST)

Handles all API communication with the server. Encapsulates error handling with the `Result<T>` pattern.

```csharp
public interface INetworkService
{
    Task<Result<TResponse>> RequestAsync<TResponse>(object request,
        CancellationToken ct = default);
}
```

#### CMS Provider (Static Data)

Wraps existing `CmsManager` static calls to make them DI-compatible. Auto-generated files are not modified.

```csharp
public interface ICmsProvider
{
    CmsItemRow GetItem(ItemNo no);
    CmsFacilityRow GetFacility(FacilityNo no);
    CmsItemBoxRow GetItemBox(ItemBoxNo no);
}

public class CmsProvider : ICmsProvider
{
    public CmsItemRow GetItem(ItemNo no) => CmsManager.GetItem(no);
    // Wraps existing static calls
}
```

#### Domain Model

Combines server API dynamic data (DTOs) with CMS static data to provide business objects consumable by ViewModels. Leverages existing Type-safe IDs (`ItemNo`, `FacilityNo`, etc.) as-is.

## 4. Navigation System

Manages screen transitions, parameter passing, and modals/popups.

```csharp
public interface INavigationService
{
    /// Navigate to the screen of the specified ViewModel
    Task NavigateToAsync<TViewModel>(object parameter = null)
        where TViewModel : ViewModelBase;

    /// Go back to previous screen
    Task GoBackAsync();

    /// Show popup/modal
    Task ShowPopupAsync<TViewModel>(object parameter = null)
        where TViewModel : ViewModelBase;

    /// Close popup
    Task ClosePopupAsync();
}
```

**Screen Types:**
* **Screen**: Full screen transition (Push/Pop stack-based)
* **Popup/Modal**: Overlay on current screen
* **Toast**: Non-blocking notification message

## 5. Global State Management

Manages shared state across multiple screens via DI.

```csharp
public class SessionState
{
    public ReactiveProperty<bool> IsLoggedIn { get; } = new(false);
    public AccountId AccountId { get; set; }
    public UserId UserId { get; set; }
    public string AuthToken { get; set; }
    public string Nickname { get; set; }
}

public class AppState
{
    public ReactiveProperty<bool> IsNetworkAvailable { get; } = new(true);
    public ReactiveProperty<bool> IsInBackground { get; } = new(false);
}
```

## 6. Error Handling Strategy

Leverages existing `EErrorCode` and `EErrorHandle`.

```
Server response error → Branch by EErrorHandle:
  ├─ None:  Ignore (ViewModel handles directly)
  ├─ Toast: UI toast message (non-blocking)
  ├─ Close: Close current screen + display error
  └─ Main: Force navigate to main + reconnect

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
| **0** | **Infrastructure setup** | VContainer installation, ReactiveProperty implementation, ViewModelBase definition, INavigationService implementation, project folder structure creation |
| **1** | Data layer definition | Verify API DTOs (use existing auto-generated), design Domain Models, establish CMS data mapping strategy |
| **2** | Service layer implementation | ICmsProvider wrapper, INetworkService interface and implementation, error handling (Result<T>) |
| **3** | ViewModel implementation | Model integration logic, state properties (ReactiveProperty), event definitions for View |
| **4** | View layer implementation | UXML structure creation and USS styling |
| **5** | View Controller implementation and binding | UXML loading, VisualElement queries, ViewModel event subscription and connection |
| **6** | Navigation connection | Screen-to-screen navigation, parameter passing, deep link entry points |
| **7** | Integration testing | E2E flow verification, error scenario testing, ViewModel unit testing |
