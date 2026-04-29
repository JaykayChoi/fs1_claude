https://chatgpt.com/c/69f0a1f9-5280-83e8-98b5-d460639ac06c

# FS1 클라이언트 아키텍처 & UI 가이드

> FS1 Unity 클라이언트의 단일 기준 문서입니다. 아키텍처, 계층 구조, UI 규칙이 변경될 때마다 이 파일을 갱신하세요.

## 1. 프로젝트 개요

* **엔진**: Unity 6 (C#)
* **아키텍처**: Application layer를 포함한 MVVM 구조 (View / ViewModel / Application Service / Application State / Store)
* **DI**: VContainer (BootstrapScene + DontDestroyOnLoad 패턴; `.claude/rules/DI_GUIDE.md` 참고)
* **UI**: UI Toolkit (UXML/USS) + UGUI (world-space 전용)
* **서버**: `ClientNetwork` 싱글톤을 통한 HTTP/REST (`UnityWebRequest` + Newtonsoft.Json)
* **Async**: 표준 `async/await` (UniTask 사용 안 함)
* **정적 데이터**: CMS 파이프라인 (Excel → 생성된 `FS1.Cms.*`)
* **Reactive primitive**: 자체 경량 `ReactiveProperty<T>` (`FS1.Core.Base`). 실제 Rx가 아님. 스트림 연산자나 조합이 필요해질 때만 R3로 마이그레이션.

---

## 2. 폴더 구조

```
Assets/Scripts/
├── Core/             # ViewModelBase, ReactiveProperty, DI scopes, HudManager, PopupManager, ToastMsg
│   BootstrapController.cs
├── Models/           # Stores (AccountStore, FacilityStore, ItemStore, CrewStore) + Application/ (state + services)
├── ViewModels/       # 기능별 ViewModels (pure C#) + ViewModelFactories
├── Views/            # View controllers (MonoBehaviour + UIDocument)
├── Factories/        # 다른 Views에서 호출하는 Popup / view factories
├── UI/               # UXML + USS (기능별 구성; 공통 요소는 Common/)
├── Game/             # Gameplay systems (World, Player, Camera, Island, Debug)
├── Cms/              # 생성된 tables + 직접 작성한 CmsProvider/CmsEx
├── Network/          # ClientNetwork, transport, protocol DTOs
├── Test/             # Integration + unit tests
└── Editor/           # Editor tools, importers
```

---

## 3. 아키텍처 & 계층 구조

```
View  →  ViewModel  →  Application Service  →  Application State  →  Store / CMS
                                            ↑
                       Scene Binder ────────┘   (state를 구독하고 scene object에 반영)
```

### 계층별 책임

| Layer | Owns | Allowed | Forbidden |
|-------|------|---------|-----------|
| **View** (MonoBehaviour + UIDocument) | UI Toolkit elements, event bindings | Element 조회, ViewModel `ReactiveProperty` 구독, ViewModel 메서드 호출 | Business logic, `Container.Resolve`, `FindAnyObjectByType<LifetimeScope>`, gameplay object 직접 접근 |
| **ViewModel** (pure C#) | UI presentation state | Store, Application State, Application Service를 생성자 주입으로 받음. `ReactiveProperty<T>` 노출 또는 위임 시 `IReadOnlyReactiveProperty<T>` 노출. Application Service 호출 | `MonoBehaviour` reference 보유, UI Toolkit type 사용, gameplay object 조작 (`PlayerController`, `CameraFollow`, …), gameplay에 영향을 주는 global UI-mode state 소유 |
| **Application Service** (pure C#) | 여러 state를 원자적으로 변경하는 cross-cutting workflow | Application State + Store 조합. Idempotent `Open` / `Close` / `Apply` 스타일 메서드 | UI 직접 접근, scene-object 접근 |
| **Application State** (pure C#) | 관심사별 단일 `ReactiveProperty`, 변경은 `Set*` 메서드로 제한 | Consumer에게 `IReadOnlyReactiveProperty<T>` 노출. Service 전용 `Set*` 변경 메서드 제공 | Public `ReactiveProperty<T>` setter, View/Scene reference |
| **Store** (pure C#) | Server-state cache + 해당 cache에 대한 domain operation | `ClientNetwork` event 구독, `IReadOnlyList<T>` slice 노출, domain helper 제공 (`HasEnoughMaterials(...)`) | `MonoBehaviour` 상속, non-server state에 `ReactiveProperty` 사용, UI 지식 보유 |
| **Scene Binder** (MonoBehaviour) | Application State를 scene-bound object에 적용 | `[SerializeField]` scene objects (`PlayerController`, `CameraFollow`, …), `[Inject]` Application State, state 구독 후 scene object에 반영 | State 소유, ViewModels 인지, 다른 UI 인지 |

### Application State / Service 규칙

UI flag가 **표시 전용**이면, 예를 들어 panel show/hide만 담당한다면 ViewModel 내부의 `ReactiveProperty<T>`로 둔다.

UI flag가 **gameplay에 영향을 준다면**, 예를 들어 input lock, camera mode, scene pause, shortcut blocking 등을 유발한다면 반드시 `Application State`에 있어야 하며, `Application Service`를 통해서만 변경되어야 한다. ViewModel은 이를 `IReadOnlyReactiveProperty<T>` 위임으로 노출하고, Scene Binder가 구독한다.

예시: `IBuildCatalogState.IsOpen`은 `BuildCatalogState`가 소유한다. `BuildCatalogService.Open()`은 이를 변경하면서 동시에 `IGameplayInputBlockState`에 적절한 blocker를 설정한다. `MainView`는 `MainViewModel`만 알고, `PlayerController`는 `GameplayInputBinder`를 통해 `IGameplayInputBlockState`만 안다.

### Multi-key blocker 패턴

Global input/camera/shortcut lock은 `HashSet<string>` blocker key를 사용한다 (`GameplayInputBlockState` 참고). 서로 다른 UI는 자기 key를 추가한다 (`"BuildCatalog"`, `"Inventory"`, `"Cutscene"`, …). 집계된 bool 값은 key가 하나도 남지 않았을 때만 false가 된다. 현재 consumer가 하나뿐이어도 절대 단일 `bool`로 대체하지 말 것.

### ViewModel lifecycle hooks (`ViewModelBase`)

`InitializeAsync(object parameter)`, `OnAppearing()`, `OnDisappearing()`, `Dispose()`.

### Data binding — `ReactiveProperty<T>`

경량 구현체는 `Core/Base/`에 있다. `Value` setter는 값이 실제로 달라졌을 때만 `ValueChanged`를 발생시킨다. `Dispose()`는 subscriber를 모두 정리한다. 다른 계층이 소유하거나 위임받은 property, 예를 들어 Application State 또는 parent ViewModel의 property를 노출할 때는 항상 **`ReactiveProperty<T>`가 아니라 `IReadOnlyReactiveProperty<T>`**로 노출한다. 이는 caller가 owner의 mutation API를 우회하지 못하게 하기 위함이다.

### Network access

ViewModel은 `ClientNetwork.Instance`를 직접 호출한다.

```csharp
var result = await ClientNetwork.Instance.ReqDevLogin(account, password);
if (result.IsSuccess) { /* result.Data */ }
```

응답은 Store subscription을 위해 `NetworkEventBus`를 통해서도 publish된다. `Network/NETWORK_API_GUIDE.md` 참고.

### CMS access

Singleton으로 등록된 `ICmsProvider`를 주입받는다. 절대 `new CmsProvider()` 하지 말고, 생성된 table을 수정하지 않는다. Type-safe ID (`ItemNo`, `FacilityNo`)는 그대로 사용한다.

---

## 4. UI Framework Strategy

| UI type | Framework |
|---------|-----------|
| Screen UI (menu, inventory, shop), popups | **UI Toolkit** (기본) |
| World-space UI (damage text, health bar) | **UGUI** |
| Heavy animation UI (gacha, card flip) | UGUI 또는 custom |

---

## 5. Resolution & Screen Setup

- **기준 해상도**: 1920×1080 (16:9, landscape). Landscape auto-rotation만 허용하며 portrait는 비활성화.
- **Safe area**: mobile에서는 root `VisualElement`에 inset을 적용한다.

### PanelSettings (UI Toolkit)

| Property | Value |
|---|---|
| Scale Mode | Scale With Screen Size |
| Reference Resolution | 1920 × 1080 |
| Screen Match Mode | Match Width Or Height |
| Match | 0.5 |

정말 override가 필요한 경우가 아니라면 모든 UIDocument에서 하나의 shared `PanelSettings` asset을 사용한다.

### Aspect-ratio support

| Ratio | Example | Note |
|---|---|---|
| 16:9 | 1920×1080 | Primary target |
| 16:10 | 1920×1200 | 약간 더 높음 |
| 21:9 | 2560×1080 | Ultra-wide — side margin 추가 |
| 18:9 | 2160×1080 | Mobile landscape |

`flex-grow`, `flex-shrink`, `%` 기반 sizing을 사용한다. 중요한 gameplay UI는 모든 지원 ratio에서 보여야 한다. 최소 16:9와 21:9에서 테스트한다.

---

## 6. UXML & USS Guidelines

### UXML — minimal example

```xml
<ui:UXML xmlns:ui="UnityEngine.UIElements">
    <ui:VisualElement name="inventory" class="screen">
        <ui:VisualElement name="inventory__header" class="header">
            <ui:Label name="inventory__title" text="Inventory" class="header__title" />
        </ui:VisualElement>
    </ui:VisualElement>
</ui:UXML>
```

Naming: BEM `block__element--modifier`. `CSHARP_CONVENTION.md`의 "UI Toolkit Naming (UXML/USS)" 참고.

- `name` attribute → BEM `block__element` (`Q<>()`에서 사용)
- `class` attribute → modifier를 포함한 BEM (USS에서 사용)

### USS rules

- Matching `.uxml`마다 하나의 `.uss`를 둔다 (동일한 파일명). Shared style은 `UI/Common/common.uss`에 둔다.
- `flex` layout을 우선 사용한다. Popup/overlay 외에는 `position: absolute`를 피한다.
- Theme token (color, spacing, font size, radius)은 USS variable을 사용한다.
- Units: 고정 크기는 `px`, responsive size는 `%`.

### USS variables (theme tokens, `UI/Common/common.uss`에 정의)

`--color-primary/secondary/bg/text/text-dim`, `--font-size-s/m/l/xl`, `--spacing-s/m/l/xl`, `--radius-s/m/l`.

### USS vs CSS gotchas

- **Pill shape**: `border-radius: 9999px` 사용 금지 (ellipse처럼 렌더링됨). 정확히 `border-radius: height/2`를 사용한다.
- **`linear-gradient()` 없음**: USS는 gradient를 지원하지 않는다. `Texture2D`를 `style.backgroundImage`로 적용한다.
- **Button defaults**: override할 때는 `.unity-button { border-width: 0; background-image: none; }`로 reset한다.
- **`gap`은 `Button`에서 불안정함**: child에 `margin-left`를 사용한다.

---

## 7. Navigation

### Scene flow

**Bootstrap → Login → Island ↔ Ocean**. 전환에는 `SceneManager.LoadScene()`을 사용한다.

### Persistent HUD ownership

`MainView`, `TopBarView`, `PopupManager`, `HudManager`, `ToastMsg`는 **ProjectLifetimeScope가 소유하는 prefab asset**이다. IslandScene/OceanScene에 scene GameObject로 직접 배치하지 않는다. 그렇게 하면 duplicate-instance bug가 발생하고 DI graph가 깨진다.

- `ToastMsg`는 `RegisterBuildCallback`에서 즉시 instantiate한다 (CMS dependency 없음, early-bootstrap toast를 위해 반드시 사용 가능해야 함).
- `MainView` / `TopBarView` / `PopupManager` / `HudManager`는 첫 `IslandScene` 또는 `OceanScene` load 시 `ProjectLifetimeScope.OnSceneLoaded`에서 lazy instantiate한다 (`SceneManager.sceneLoaded`에 구독). 이들은 `RegisterBuildCallback` 중에 resolve하면 안 된다 (BootstrapScene/LoginScene 위에 나타날 수 있음). 또한 `BootstrapController`가 resolve해서도 안 된다 (LoginScene 위에 나타날 수 있음). 한 번 생성되면 `.DontDestroyOnLoad()`를 통해 모든 scene transition 이후에도 살아남는다. `OnSceneLoaded` handler는 `persistentHudCreated` flag를 추적하여 단 한 번만 생성되도록 보장한다.
- 각 prefab은 `RegisterComponentInNewPrefab(prefab, Lifetime.Scoped).DontDestroyOnLoad()`로 등록한다.
- CMS에 의존하거나 gameplay scene 이전에 나타나면 안 되는 새 persistent HUD prefab을 추가할 때는 `RegisterComponentInNewPrefab`으로 등록하고, 기존 네 개와 함께 `OnSceneLoaded` 안에서 resolve한다. `RegisterBuildCallback`에 추가하지 않는다.

### In-scene HUD (`HudManager`)

Full-screen HUD transition을 관리한다.

```csharp
public sealed class HudManager : MonoBehaviour
{
    public void SetRoot(HudViewBase root);          // root HUD calls in Start
    public void NavigateTo(HudViewBase target);     // push current, show target
    public bool GoBack();                           // pop stack, restore shortcut
    public bool HandleBackButton();                 // OnBackRequested first, then GoBack
    public void ForceCloseAll();                    // reset to root
    public bool CanGoBack { get; }
}
```

모든 navigable HUD view는 `HudViewBase`를 상속한다. Override hook:

- `OnEnterHud(object shortcut)` — state 복원 (`null` = fresh entry).
- `OnLeaveHud()` — state preservation을 위한 shortcut 반환.
- `OnBackRequested()` — 내부에서 back을 소비하려면 `true` 반환 (예: sub-panel 닫기).
- `OnLocaleChanged()` — CMS-text-derived UI refresh (base가 자동 실행; Section 13 참고).

Visibility는 `SetActive`가 아니라 `rootVisualElement.style.display`로 관리한다.

### Popups (`PopupManager`)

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

모든 popup view는 `PopupViewBase`를 상속한다.

- UXML: root의 첫 child는 `<block>__backdrop` (click → close); backdrop의 첫 child는 `<block>__panel` (StopPropagation).
- `root`/`backdrop`/`panel`은 첫 `OpenPopup()` 호출 시 lazy-locate한다 (UIDocument의 `rootVisualElement`는 `Awake` 이후 `OnEnable`에서 설정됨).
- `OpenPopup()`은 show + register를 수행한다. `RequestClose()`는 hide + unregister를 수행한다.
- `OpenPopupAsync()`는 confirmation dialog용 `Task<bool>`을 반환한다 (`SetResult(bool)`로 resolve).
- `OnLocaleChanged()`는 popup이 열려 있을 때만 호출된다.

#### Popup creation pattern (Factory)

Runtime argument를 받는 popup (facility id, item 등)은 View에서 직접 생성하지 않는다. 대신:

1. Popup `View`는 `[Inject] Construct(XxxViewModelFactory)`를 선언하고 `OpenPopup(arg)` entry point를 노출한다.
2. `XxxViewModelFactory` (`Lifetime.Singleton`)는 shared Store/State를 주입받고 호출마다 fresh ViewModel을 만든다.
3. `XxxFactory` (`Lifetime.Singleton`)는 `IObjectResolver` + prefab + ViewModelFactory를 주입받고, `resolver.Instantiate(prefab)`로 View를 lazy instantiate한 뒤 cache하고 재사용한다. Caller (`MainView` 등)는 `factory.Open(arg)`만 호출한다.

#### Popup UXML structure

```xml
<!-- backdrop is always the first child of the UXML root -->
<ui:VisualElement name="my-popup__backdrop" class="popup__backdrop">
    <!-- panel is always the first child of backdrop -->
    <ui:VisualElement name="my-popup__panel" class="my-popup__panel">
        ...
    </ui:VisualElement>
</ui:VisualElement>
```

Popup prefab은 `ProjectLifetimeScope`에 **asset**으로 `RegisterInstance(prefab)` 등록한다. 언제 instantiate할지는 Factory가 결정한다. View에서 `Object.Instantiate(prefab)`로 popup을 직접 생성하지 않는다.

USS: `.popup__backdrop`은 반드시 `position: absolute; left/right/top/bottom: 0;`을 사용해 화면 전체를 덮어야 한다.

### Back-button priority (`MainView.Update`)

1. `PopupManager.HandleBackButton()` → topmost popup 닫기
2. `HudManager.HandleBackButton()` → `OnBackRequested()` 실행 후 `GoBack()`
3. `viewModel.ToggleMenu()` → 기본 동작

### Transition timing

Screen push/pop: 0.25–0.35s. Popup open/close: 0.2–0.3s. Toast: 0.15s / 2s / 0.15s.

### USS class를 통한 transition (GPU-accelerated)

```css
.screen--entering { opacity: 0; translate: 50px 0;
    transition: opacity 0.3s ease-out, translate 0.3s ease-out; }
.screen--visible  { opacity: 1; translate: 0 0; }
.screen--exiting  { opacity: 0; translate: -50px 0;
    transition: opacity 0.2s ease-in, translate 0.2s ease-in; }
```

---

## 8. UGUI (World Space)

- Render Mode: World Space (CanvasScaler 사용 안 함 — transform-based scaling).
- Text는 TextMeshPro (`TMP_Text`)를 사용한다.
- Damage numbers, floating text, health bars는 pool한다.
- Non-interactive element의 `Raycast Target`을 비활성화한다.
- Dynamic element와 static element는 서로 다른 canvas로 분리한다.
- Business logic은 ViewModel을 통해 route한다.
- Prefab files: PascalCase. Hierarchy prefix: `[World] DamageText`.

---

## 9. Stores & Application Layer (DI Singletons)

### Stores

Store는 pure C# class이며 (`MonoBehaviour`가 아님) VContainer singleton으로 등록한다. Store는 `ClientNetwork` event를 구독하고 server state를 in-memory cache에 mirror한다.

모든 Store는 반드시 다음을 지켜야 한다.

1. `IXStore` interface와 함께 정의하고, consumer에게 필요한 slice만 노출한다 (`IReadOnlyList<T>`, domain helper 등). 직접 변경 가능한 `List<T>`를 외부에 노출하면 안 된다.
2. Interface와 self 모두로 등록한다.
   ```csharp
   builder.Register<ItemStore>(Lifetime.Singleton).As<IItemStore>().AsSelf();
   ```
3. `RegisterBuildCallback`에서 eager resolve하여 첫 server response가 도착하기 전에 `ClientNetwork` subscription이 활성화되도록 한다.
4. Domain-state predicate는 Store 자체에 둔다. ViewModel에 두지 않는다. 예: `IItemStore.HasEnoughMaterials(CmsFacilityRow)`는 `ItemStore`의 책임이지 `MainViewModel`의 책임이 아니다.

### Application State

`Models/Application/`에 위치한 pure C# object로, 관심사별 단일 `ReactiveProperty<T>`를 보유한다. Reader에게는 `IReadOnlyReactiveProperty<T>`를 노출하고, 변경은 Application Service 전용 `Set*` 메서드로만 허용한다. `Lifetime.Singleton`으로 `.As<IXxxState>().AsSelf()` 등록한다.

### Application Service

`Models/Application/`에 위치한 pure C# object로, 여러 Application State와 Store를 조합하여 idempotent command (`Open()`, `Close()`, `Apply(...)`)를 수행한다. "BuildCatalog를 열면 player movement를 block하고 camera drag도 강제한다" 같은 workflow를 정의하는 단일 지점이다. 이 workflow를 여러 ViewModel에 흩뿌리지 않는다. `Lifetime.Singleton`으로 `.As<IXxxService>().AsSelf()` 등록한다.

### ViewModel binding to Application Layer

ViewModel은 모든 dependency의 **interface**를 생성자 주입받는다. Concrete class를 주입받지 않는다.

```csharp
public MainViewModel(
    IBuildCatalogService buildCatalogService,
    IBuildCatalogState   buildCatalogState,
    IFacilityStore       facilityStore,
    IItemStore           itemStore) { ... }

public IReadOnlyReactiveProperty<bool> IsBuildCatalogOpen => buildCatalogState.IsOpen;

public void OnConstructClicked() => buildCatalogService.Open();
```

---

## 10. Error Handling

```
Server response error (EErrorHandle):
  None  → ignore (ViewModel handles)
  Toast → toast (non-blocking)
  Close → current screen 닫기 + error 표시
  Login → LoginScene으로 강제 이동 + reconnect

Network error:
  Timeout      → retry popup
  NoNetwork    → offline notice + wait
  InvalidToken → auto re-login
```

`ToastMsg.Show(message, duration)`은 허용된 유일한 global toast entry point다. Static method는 `ProjectLifetimeScope`가 instantiate한 singleton에 위임한다. `Object.FindObjectOfType<ToastMsg>()`를 호출하지 않는다.

---

## 11. Scenes

| Scene | Role |
|-------|------|
| Bootstrap | DI initialization, CMS load, auth check, persistent HUD instantiation |
| Login | Authentication |
| Island | Main settlement scene. Scene-bound objects (`PlayerController`, `CameraFollow`, `IslandLifetimeScope`, `GameplayInputBinder`, `FacilitySpawner`)를 포함한다. Persistent HUD는 IslandScene이 아니라 `ProjectLifetimeScope`가 소유한다. |
| Ocean | World-map sea scene. 동일한 persistent HUD를 사용한다. Scene-only `OceanLifetimeScope`는 필요한 ocean-specific binder/spawner를 등록한다. |

### DI가 필요한 새 scene 추가

새 scene에 `ProjectLifetimeScope`로부터 `[Inject]`를 받아야 하는 MonoBehaviour가 있다면:

1. Child `XxxLifetimeScope`를 만들고 scene-only component마다 `RegisterComponentInHierarchy<T>()`를 등록한다.
2. LifetimeScope GameObject를 scene에 배치한다.
3. `parentReference.TypeName = "FS1.Core.DI.ProjectLifetimeScope"`로 설정하여 persistent root를 자동으로 찾게 한다.
4. Play mode에서 `VContainerException: No such registration of type: …`가 없는지 확인한다.

전체 절차와 migration trigger는 `.claude/rules/DI_GUIDE.md` 참고.

---

## 12. Performance

### UI Toolkit

- 깊은 nesting을 피한다 (>5 levels).
- Element를 제거/재추가하는 대신 `display: none` / `.hidden`을 사용한다.
- `Awake()`에서 `Q<>()` 결과를 cache한다.
- Opacity/translate/scale에는 C# tween보다 USS transition을 우선 사용한다 (GPU).

### ListView virtualization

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

- 안정적인 virtualization을 위해 항상 `fixedItemHeight`를 설정한다.
- `makeItem` template은 단순하게 유지한다 (<20 elements).
- `bindItem`에서 allocation을 최소화한다.
- 500개 이상 item에서 scroll을 테스트한다.

### Sprite atlases

- Feature별로 grouping한다 (major feature당 atlas 1개). 최대 2048×2048.

### UGUI world space

- Spawn되는 UI는 pool한다. Non-interactive element의 `Raycast Target`을 비활성화한다. Dynamic/static element는 서로 다른 canvas로 분리한다.

---

## 13. Text & Localization

### General

- CJK에는 Unity dynamic SDF를 사용한다.
- UXML이나 C#에 display string을 hardcode하지 않는다.
- Text element는 flexible size를 유지한다.

### Two systems (hybrid)

| Text source | System | Reason |
|---|---|---|
| **CMS data** (item names, descriptions, enum_text, …) | `CmsLocalization` (custom) | Computed property용 synchronous API. Row-based key. 수천 개 entry를 memory-efficient하게 처리 |
| **Static UI text** (button labels, dialogs, "Confirm"/"Cancel") | `LocalizedString` (Unity official) | Designer-friendly Inspector binding. Locale change 시 auto-refresh |

두 시스템은 동일한 `LocalizationSettings` / locale을 공유한다.

### A. CMS text — usage

Schema field가 `type: text` 또는 `type: text.array`이면 codegen이 locale-aware accessor를 생성한다.

- **Single text** (`type: text`): `row.Name` 사용 — localized text 반환. Raw Korean source는 `row.NameSource`에 있다 (직접 사용하지 않음).
- **Array text** (`type: text.array`): helper `row.GetLocalizedTexts(index)` 사용. Raw `List<string>`는 `row.Texts`에 있다 (source가 정말 필요한 경우에만 사용).

Enum display string용 convenience helper:

```csharp
string label = CmsEx.GetLocalizedEnumText(nameof(EConstructCategory), (int)cat);
```

**Wrong patterns**:

```csharp
label.text = item.NameSource;             // ❌ localization 우회
label.text = enumTextRow.Texts[index];    // ❌ raw KO
private string cached = item.Name;        // ❌ locale change 시 stale
```

**Locale-change refresh — base classes가 자동 처리**: `HudViewBase`와 `PopupViewBase`는 `CmsLocalization.LocaleChanged`를 자동 구독한다. Derived view는 `OnLocaleChanged()`만 override하면 된다.

```csharp
protected override void OnLocaleChanged()
{
    nameLabel.text = item.Name;
    PopulateCategories();   // CMS text를 사용하는 UI re-render
}
```

- `HudViewBase.OnLocaleChanged`는 HUD visibility와 관계없이 호출된다.
- `PopupViewBase.OnLocaleChanged`는 popup이 열려 있을 때만 호출된다.
- Context id를 받는 popup은 `OpenPopup(...)`에서 id를 저장하고 `OnLocaleChanged` 안에서 ViewModel을 다시 initialize한다. `ProductionPopupView` 참고.

### B. Static UI text — usage

`LocalizedString` 예: `CommonUI` table의 `Loc_Storage`.

**Code binding** (UI Toolkit):

```csharp
[SerializeField] private LocalizedString confirmLabel; // Inspector → CommonUI / common.confirm

void OnEnable()  => confirmLabel.StringChanged += OnConfirmChanged;
void OnDisable() => confirmLabel.StringChanged -= OnConfirmChanged;
private void OnConfirmChanged(string value) => button.text = value;
```

`StringChanged`는 subscription 시점과 모든 locale change 때 호출된다.

**UGUI binding**: `LocalizeStringEvent` component를 추가하고, Inspector에서 table+entry를 선택한 뒤 `OnUpdateString`을 `Text.SetText`에 연결한다. 코드가 필요 없다.

**One-shot lookup** (logs, non-UI):

```csharp
string msg = LocalizationSettings.StringDatabase.GetLocalizedString("CommonUI", "common.confirm");
```

### C. Locale switching

```csharp
LocalizationSettings.SelectedLocale = LocalizationSettings.AvailableLocales.GetLocale("en"); // or "ko"
```

이는 `LocalizedString.StringChanged`, `LocalizeStringEvent`, `CmsLocalization.LocaleChanged`를 발생시킨다.

---

## 14. View-Mode Policy

**Active mode: TopDown** (rectangular grid, `cellSize (1,1,0)`). 모든 신규 개발은 이를 기준으로 한다. **QuarterView** (isometric `*QV.cs` + `MainSceneQV.unity`)는 frozen `[System.Obsolete]` archive이며 확장하지 않는다.

- `Grid.CellToWorld()`를 사용한다. Cell-to-world math를 hardcode하지 않는다.
- Tile coordinate는 rectangular이다 (x=right, y=up). `WorldToCell()`은 horizontal move에 대해 일관된 X를 반환해야 한다.
- Sprite/art는 top-down orthographic을 기준으로 한다.
- Non-QV code에서는 `Iso`/`iso` naming을 `Flat`/`Rect`로 교체한다.

---

## 15. Coding Rules for AI Agents

1. **CMS-generated files 수정 금지**: `Cms.cs`, `Const.cs`, `Enum.cs`. 접근은 `ICmsProvider` / `CmsEx`를 통해서만 한다.
2. **Dependency direction**: View → ViewModel → Application Service / State → Store. Reverse reference 금지. View는 Store나 Service를 직접 보면 안 된다.
3. **DI access in Views**: View는 `[Inject]` constructor-style method만 사용한다. `FindAnyObjectByType<ProjectLifetimeScope>()`, `Container.Resolve<>()`, View에서 `new ViewModel(...)`은 금지다. 유일한 예외는 `BootstrapController`이며, CMS init 이후 persistent HUD prefab을 instantiate하기 위해 `IObjectResolver`를 받는다.
4. **Business code에서 service locator 금지**: Store, ViewModel, Application Service, Application State는 dependency를 constructor로만 받아야 한다.
5. **VContainer-managed prefab에서 MonoBehaviour singleton (`static instance` guard) 금지**. Container가 single instance를 보장한다.
6. **Async**: 표준 `async Task` 사용. Screen을 떠날 때 cancellation을 위해 `CancellationToken`을 전달한다.
7. **Network**: ViewModel은 `ClientNetwork.Instance`를 직접 호출한다. `INetworkService`/`INavigationService`를 만들지 않는다 (Section 19 참고).
8. **Block-scoped namespace만 사용**: Unity target은 C# 9이므로 `namespace X;`를 사용하지 않는다.

---

## 16. Naming Reference

| Item | Convention | Example |
|---|---|---|
| ViewModel class | `{Feature}ViewModel` | `InventoryViewModel` |
| ViewModel factory | `{Feature}ViewModelFactory` | `ProductionPopupViewModelFactory` |
| Popup factory | `{Feature}Factory` | `ProductionPopupFactory` |
| View Controller class | `{Feature}View` | `InventoryView` |
| Scene Binder | `{Concern}Binder` | `GameplayInputBinder` |
| Application State | `{Concern}State` + `I{Concern}State` | `BuildCatalogState`, `IBuildCatalogState` |
| Application Service | `{Concern}Service` + `I{Concern}Service` | `BuildCatalogService`, `IBuildCatalogService` |
| Store | `{Domain}Store` + `I{Domain}Store` | `ItemStore`, `IItemStore` |
| LifetimeScope | `{Scope}LifetimeScope` | `IslandLifetimeScope` |
| UXML/USS file | `{feature}-view.{uxml,uss}` (kebab) | `inventory-view.uxml` |
| UXML element name | BEM `block__element` | `inventory__item-list` |
| USS class | BEM with modifiers | `.inventory__item--selected` |
| UGUI prefab | PascalCase | `DamageText.prefab` |

---

## 17. Checklist — New UI Feature

- [ ] Framework 선택 (기본은 UI Toolkit; world space는 UGUI).
- [ ] `UI/{Feature}/` 아래 UXML + matching USS 생성.
- [ ] `ViewModels/{Feature}/` 아래 ViewModel 생성 (pure C#, interface-based dependencies).
- [ ] `Views/{Feature}/` 아래 View Controller 생성 (MonoBehaviour + UIDocument). `[Inject] Construct(...)` 사용. `FindAnyObjectByType<LifetimeScope>` 또는 `Container.Resolve` 사용 금지.
- [ ] Feature가 gameplay state에 영향을 주면 (input lock, camera, pause): `Models/Application/`에 `IXxxState` + `IXxxService` 추가. `IGameplayInputBlockState` blocker key 재사용. 새 global lock primitive 추가 금지.
- [ ] Feature에 scene-bound side effect가 있으면 relevant scene에 `XxxBinder` MonoBehaviour 추가 후 scene의 `LifetimeScope.RegisterComponentInHierarchy<T>()`로 등록.
- [ ] ViewModel과 필요한 factory를 `ProjectLifetimeScope`에 등록. Persistent Views: prefab + `RegisterComponentInNewPrefab(...).DontDestroyOnLoad()`. Popup prefabs: `RegisterInstance(prefab)` + `Factory` + `ViewModelFactory`.
- [ ] Feature에 새 scene이 있으면 `{Scene}LifetimeScope` 생성, `parentReference.TypeName = "FS1.Core.DI.ProjectLifetimeScope"` 설정 (`DI_GUIDE.md` 참고).
- [ ] `Awake()` / `Start()`에서 bind하고 `OnDestroy()`에서 unbind. View에서 `viewModel.Dispose()` 호출 금지 — VContainer가 scoped ViewModel을 dispose한다.
- [ ] View가 CMS text를 사용하면 `OnLocaleChanged()` override.
- [ ] UXML names + USS classes에 BEM 사용.
- [ ] 16:9 + 21:9에서 테스트.
- [ ] 필요한 경우 500개 이상 item으로 ListView virtualization 검증.

---

## 18. UI Toolkit Verification via unity-cli

`unity-cli screenshot`은 UI Toolkit을 capture하지 못한다 (별도 overlay). Play mode에서는 `unity-cli exec`로 `resolvedStyle`을 조회한다.

```bash
unity-cli exec --usings "UnityEngine.UIElements" "
var root = GameObject.Find(\"UI\").GetComponent<UIDocument>().rootVisualElement;
var btn = root.Q<Button>(\"main-hud__menu-button\");
return $\"{btn?.resolvedStyle.width}x{btn?.resolvedStyle.height}\";"
```

Position, size, color, backgroundImage, opacity, display, visibility를 검증한다.

---

## 19. Future Architecture Evolution

- **Service Layer (`Services/`)**: `INetworkService`, `INavigationService`. ViewModel unit test에서 network mocking이 필요하거나 second transport가 추가될 때 도입한다. (`ICmsProvider`는 이미 존재한다.)
- **Result\<T\> error pattern**: 여러 endpoint에 걸쳐 일관된 retry logic이 필요할 때 추가한다. 현재는 `NetworkResponse<T>.IsSuccess`/`ErrorData`로 충분하다.
- **R3 migration**: stream operators (`Where`, `CombineLatest`, `Throttle`)가 필요해질 때 `ReactiveProperty<T>`를 교체한다.
- **VContainerSettings Project Root LifetimeScope**: child LifetimeScope가 4개 이상이 되거나 `ProjectLifetimeScope`를 prefab/package로 배포해야 할 때 migration한다. Trigger와 migration procedure는 `DI_GUIDE.md` Section 4와 Section 5 참고.

---

## 20. Common UI Components (Common/)

### TopBarView — currency display

좌상단 currency (Gold/Gem/Labor)는 전용 GameObject에 둔다 (MainView의 child가 아님). `sortingOrder: 1`로 설정해 MainView (`sortingOrder: 0`)보다 위에 렌더링되게 한다.

| Layer | Path |
|---|---|
| UXML | `UI/Common/top-bar.uxml` |
| USS | `UI/Common/top-bar.uss` |
| ViewModel | `ViewModels/Common/TopBarViewModel.cs` |
| View | `Views/Common/TopBarView.cs` |

외부에서 update:

```csharp
topBarView.ViewModel.Gold.Value = "1,000";
topBarView.ViewModel.GemCount.Value = "50";
topBarView.ViewModel.Labor.Value = "3/10";
```

새 currency slot을 추가하려면 `top-bar.uxml`에 `top-bar__res-cell`을 추가하고 `TopBarViewModel`에 matching `ReactiveProperty<string>`를 추가한다. Currency를 `main-view.uxml` / `MainViewModel` 안에 넣지 않는다.

### ToastMsg — global toast

`ToastMsg.Show(message, duration)`은 허용된 유일한 entry point다. 기본 duration은 3s. Instance는 `ProjectLifetimeScope`의 `RegisterBuildCallback`에서 생성되고 `.DontDestroyOnLoad()`로 유지된다. `ToastMsg`를 수동 instantiate하거나 scene에 직접 배치하지 않는다.

---

## 21. CmsEx Rules — Raw CMS Iteration 금지

Non-primary field로 row를 찾기 위해 `CmsManager.GetAllXxxRows()`를 순회하지 않는다. 대신 `CmsEx.cs`에 derived `Dictionary`를 추가하고 사용한다.

```csharp
// ✅ Correct
if (CmsEx.EnumTextRowByEnum.TryGetValue("EConstructCategory", out var row)) { ... }

// ❌ Forbidden
foreach (var row in CmsManager.GetAllEnumTextRows())
    if (row.Enum == "EConstructCategory") { ... }
```

새 derived map 추가 방법:

1. Private backing field + public lazy property를 `CmsEx`에 추가한다.
2. Private `LoadXxx()`에서 map을 한 번 build한다.
3. `Clear()`에서 field를 reset한다.
4. Call site에서는 property를 사용한다. Lookup을 위해 `GetAllXxxRows()`를 직접 사용하지 않는다.
5. 모든 `CmsManager.Clear()` 옆에 `CmsEx.Clear()`를 추가한다.