<!-- 이 파일은 한글 번역본입니다. Claude는 이 파일을 읽지 않습니다. -->

# FS1 클라이언트 UI 개발 가이드

> CLIENT_ARCHITECTURE.md 문서를 기반으로 합니다. 전체적인 컨텍스트 파악을 위해 해당 문서를 먼저 읽어주세요.

## 1. UI 흐름 개요 (UI Flow Overview)

### 핵심 흐름 (Core Flow)
```
Login → Main(InGame)
```

- **Login**: 초기 인증 화면
- **Main**: 주 게임플레이 화면 (로그인 후 항상 표시됨)
- **Main UI 흐름** (메뉴, 기능 등): 미정 — 기획이 진행됨에 따라 정의될 예정입니다.

### 빌드 타겟 (Build Targets)
- **모바일** (기본)
- **PC** (Steam)
- 웹 빌드 없음

---

## 2. 해상도 및 화면 설정

### 타겟 해상도
- **기준 해상도(Reference Resolution)**: 1920 x 1080 (16:9, 가로 모드)
- **화면 방향**: 자동 회전 (가로 좌/우만 허용, 세로 모드 비활성화)

### PanelSettings 설정 (UI Toolkit)
| 속성 (Property) | 값 (Value) |
|----------|-------|
| 비율 모드 (Scale Mode) | 화면 크기에 맞춤 (Scale With Screen Size) |
| 기준 해상도 (Reference Resolution) | 1920 x 1080 |
| 화면 매치 모드 (Screen Match Mode) | 너비 또는 높이 매치 (Match Width Or Height) |
| 매치 (Match) | 0.5 |

특정 오버라이드가 필요한 경우를 제외하고, 모든 UIDocument에 걸쳐 단일 공유 `PanelSettings` 에셋이 사용됩니다.

### 다중 종횡비(화면비) 지원
| 화면 비율 | 예시 | 참고 |
|--------------|---------|-------|
| 16:9 | 1920x1080 | 기본 타겟 |
| 16:10 | 1920x1200 | 약간의 세로 영역 추가 |
| 21:9 | 2560x1080 | 울트라 와이드, 양옆 여백(padding) 추가 |
| 18:9 | 2160x1080 | 모바일 가로 모드 |

- 반응형 레이아웃을 위해 USS에서 `flex-grow`, `flex-shrink` 및 백분율(%) 기반 크기 조정을 사용하세요.
- 중요한 게임플레이 UI는 지원되는 모든 비율에서 잘려 보이지 않아야 합니다.
- 최소 16:9 및 21:9 비율에서 테스트하세요.

### 안전 영역 (Safe Area)
- 노치/컷아웃이 있는 기기를 고려하세요.
- 모바일 플랫폼에서는 C#을 통해 루트 VisualElement에 안전 영역 인셋(inset)을 적용하세요.

---

## 3. UI 프레임워크 전략

| UI 유형 | 프레임워크 | 예시 |
|---------|-----------|---------|
| 화면 UI (메뉴, 인벤토리, 상점) | **UI Toolkit** | 영웅 상세, 인벤토리, 우편함 |
| 팝업/모달 | **UI Toolkit** | 확인 다이얼로그, 보상 표시 |
| 월드 스페이스 UI | **UGUI** | 데미지 텍스트, 체력 바, 미니맵 |
| 복잡한 애니메이션 UI | **UGUI 또는 커스텀** | 가챠 애니메이션, 카드 뒤집기 |

**규칙**: UI Toolkit이 기본입니다. UGUI는 월드 스페이스나 무거운 애니메이션 처리에만 사용하세요.

---

## 4. 폴더 구조

```
Assets/Scripts/
├── ViewModels/              # 화면별 ViewModel (순수 C#)
│   ├── Login/
│   └── Main/
├── Views/                   # View Controllers (MonoBehaviour)
│   ├── Login/
│   └── Main/
└── UI/                      # UXML + USS 파일
    ├── Login/
    │   ├── login-view.uxml
    │   └── login-view.uss
    ├── Main/
    │   ├── main-view.uxml
    │   └── main-view.uss
    └── Common/              # 공유 컴포넌트 (버튼, 카드, 바)
        ├── common.uss       # 전역 공유 스타일
        ├── popup-base.uxml
        └── list-item.uxml

Assets/
├── Prefabs/
│   └── UI/
│       └── WorldSpace/      # UGUI 프리팹 (데미지 텍스트, 체력 바)
└── Resources/
    └── Art/
        └── UI/
            ├── Backgrounds/
            ├── Icons/
            ├── Sprites/
            └── Fonts/
```

---

## 5. 네임스페이스 컨벤션

```csharp
namespace FS1.UI              // UXML/USS 관련 유틸리티
namespace FS1.ViewModels      // 모든 ViewModels
namespace FS1.Views           // 모든 View Controllers
namespace FS1.Views.Login     // Login 뷰
namespace FS1.Views.Main      // Main 뷰
namespace FS1.ViewModels.Login // Login 뷰 모델
namespace FS1.ViewModels.Main  // Main 뷰 모델
```

---

## 6. MVVM 바인딩 패턴

### 의존성 방향은 엄격하게 단방향입니다
```
View (UXML + View Controller)
  │  ReactiveProperty 변경 구독 (subscribes to ReactiveProperty changes)
  │  UI 이벤트를 ViewModel 메서드로 전달 (forwards UI events to ViewModel methods)
  ▼
ViewModel (순수 C#)
  │  Service 호출, ReactiveProperty<T> 업데이트 (calls Services, updates ReactiveProperty<T>)
  ▼
Service / Model
```

역참조는 허용되지 않습니다.

### View Controller 예시

```csharp
using UnityEngine;
using UnityEngine.UIElements;

namespace FS1.Views.Inventory;

[RequireComponent(typeof(UIDocument))]
public sealed class InventoryView : MonoBehaviour
{
    private InventoryViewModel viewModel;
    private VisualElement root;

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
        viewModel.Gold.ValueChanged += OnGoldChanged;
        viewModel.Items.ValueChanged += OnItemsChanged;
        closeButton.clicked += viewModel.OnCloseRequested;
    }

    private void UnbindEvents()
    {
        viewModel.Gold.ValueChanged -= OnGoldChanged;
        viewModel.Items.ValueChanged -= OnItemsChanged;
        closeButton.clicked -= viewModel.OnCloseRequested;
    }
}
```

### ViewModel 예시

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

    public override void Dispose()
    {
        Gold.Dispose();
        Items.Dispose();
    }
}
```

---

## 7. UXML 및 USS 가이드라인

### UXML 구조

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

### BEM 네이밍 규칙

```
block-name__element-name--modifier-name
```

| 구성 요소 | 예시 |
|-----------|---------|
| Block (블록) | `inventory`, `login-form`, `hero-detail` |
| Element (요소) | `inventory__item-list`, `login-form__submit-button` |
| Modifier (수식어) | `button--primary`, `card--selected`, `panel--hidden` |

- `name` 속성: C# `Q<>()` 쿼리에 사용됨 — BEM `block__element` 구조를 사용하세요.
- `class` 속성: USS 스타일링에 사용됨 — 수식어가 포함된 BEM 구조를 사용하세요.
- 프레젠테이션용 이름이 아닌 의미론적(semantic) 이름을 사용하세요: `button--green` 대신 `button--confirm`.

### USS 컨벤션

```css
/* 파일명: inventory-view.uss */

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

.inventory__item--selected {
    border-color: rgb(255, 200, 0);
    border-width: 2px;
}

/* common.uss의 공유 유틸리티 클래스 */
.screen {
    flex-grow: 1;
    width: 100%;
    height: 100%;
}

.hidden {
    display: none;
}
```

**USS 규칙**:
- `.uxml` 파일당 하나의 `.uss` 파일 (동일한 이름)
- 공유 스타일은 `Common/common.uss`에 작성합니다.
- `flex` 레이아웃을 기본 레이아웃 메커니즘으로 사용하세요.
- 절대 위치 지정(absolute positioning)을 피하고, flex 기반 레이아웃을 선호하세요.
- 테마 값(색상, 간격, 폰트 크기)에는 USS 변수를 사용하세요.
- 단위: 고정 크기에는 `px`, 반응형 크기에는 `%`를 사용하세요.

### USS와 CSS의 차이점 및 주의사항 (중요)

- **캡슐/알약 모양**: `border-radius: 9999px`를 사용하지 마세요. USS는 이를 타원으로 렌더링합니다. 항상 정확한 `border-radius: height/2`를 사용하세요 (예: `height: 72px` → `border-radius: 36px`).
- **`linear-gradient()` 지원 안 함**: USS는 CSS 그라데이션을 지원하지 않습니다. C#에서 생성한 `Texture2D`를 `style.backgroundImage`를 통해 적용하세요.
- **버튼 기본값**: Unity의 `Button`에는 내장된 `.unity-button` 스타일이 있습니다. 초기화하려면 `.parent .unity-button { border-width: 0; background-image: none; }`으로 오버라이드하세요.
- **`Button` 요소에서 `gap`의 불안정성**: 대신 자식 요소에 `margin-left`를 사용하세요:
  ```css
  /* 피해야 할 방식 */
  .my-button { gap: 14px; }
  /* 권장 방식 */
  .my-button__text-area { margin-left: 14px; }
  ```

### USS 변수 (테마)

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

## 8. UGUI (월드 스페이스 UI 전용)

### 캔버스 설정
- **렌더 모드(Render Mode)**: World Space
- CanvasScaler가 필요하지 않습니다 (월드 스페이스 크기 조정은 트랜스폼 기반입니다).

### 명명 규칙
- 프리팹 파일: `PascalCase` (예: `DamageText.prefab`, `HealthBar.prefab`)
- 계층 구조 접두사: `[World] DamageText`

### 규칙
- 모든 텍스트는 TextMeshPro (`TMP_Text`)를 사용합니다.
- 자주 생성되는 요소(데미지 숫자, 플로팅 텍스트)는 풀링(Pool)하세요.
- UGUI 월드 스페이스 UI에는 비즈니스 로직이 포함되어서는 안 됩니다. 가능한 경우 여전히 ViewModel을 거쳐 라우팅해야 합니다.

---

## 9. 네비게이션 및 화면 전환

### 화면 유형
| 유형 | 동작 | 예시 |
|------|----------|---------|
| Screen (화면) | 전체 화면 전환, 스택 Push/Pop | 메인(Main) → 인벤토리 |
| Popup/Modal (팝업) | 현재 화면 위에 오버레이 | 확인 다이얼로그, 보상 획득 |
| Toast (토스트) | 논블로킹(Non-blocking), 자동 닫힘 | "아이템을 획득했습니다!" |

### 화면 전환 타이밍
- 화면 Push/Pop: 0.25초 ~ 0.35초
- 팝업 열기/닫기: 0.2초 ~ 0.3초
- 토스트 표시: 페이드 인 0.15초, 유지 2초, 페이드 아웃 0.15초

### USS 클래스를 통한 전환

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

### 팝업 패턴

모든 팝업은 `PopupViewBase`를 확장하며 다음 UXML 구조를 따릅니다:

```xml
<ui:VisualElement name="my-popup__backdrop" class="popup__backdrop">
    <ui:VisualElement name="my-popup__panel" class="my-popup__panel">
        ...
    </ui:VisualElement>
</ui:VisualElement>
```

`PopupViewBase`는 `root.ElementAt(0)`과 `backdrop.ElementAt(0)`을 통해 각각 백드롭과 패널을 찾습니다 — 기본 클래스에 이름 결합(name coupling)이 발생하지 않습니다.

**USS 요구사항**: 화면을 채우기 위해 `.popup__backdrop`은 반드시 `position: absolute; left: 0; right: 0; top: 0; bottom: 0;`을 사용해야 합니다.

### HUD 뷰 패턴

씬 내의 전체 화면 뷰는 `HudViewBase`를 확장합니다:
- 상태 보존을 위해 `OnEnterHud(object shortcut)` 및 `OnLeaveHud()`를 구현하세요.
- 뷰 내부에 뒤로 가기가 가능한 하위 상태가 있는 경우 `OnBackRequested()`를 오버라이드하세요.
- 가시성은 (`SetActive`가 아닌) `rootVisualElement.style.display`를 통해 관리됩니다.

---

## 10. ListView 및 가상화(Virtualization)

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

**성능 참고 사항**:
- 일관된 가상화를 위해 항상 `fixedItemHeight`를 설정하세요.
- `makeItem` 템플릿을 단순하게 유지하세요 (요소 20개 미만).
- `bindItem`에서의 메모리 할당을 최소화하세요.
- 500개 이상의 항목으로 스크롤 성능을 테스트하세요.

---

## 11. 텍스트 및 현지화 (Localization)

- CJK(한중일) 문자를 위해 Unity의 동적 SDF 폰트 렌더링을 사용하세요.
- UXML이나 C#에 표시할 문자열을 절대 하드코딩하지 마세요.
- 텍스트 요소의 크기를 유연하게 유지하세요 (텍스트에 고정 너비를 피하세요).

---

## 12. 성능 가이드라인

### UI Toolkit 관련 사항
- 깊은 중첩을 피하세요 (VisualElement 5단계 이하).
- 요소를 제거/다시 추가하는 대신 `display: none` (USS `.hidden` 클래스)을 사용하세요.
- 런타임 시 `Q<>()` 호출을 최소화하세요 — `Awake()`에서 참조를 캐시하세요.
- USS 전환(transition)은 GPU 가속을 받습니다: 불투명도/이동/비율 조정에 C# 트윈(tween)보다 USS 전환을 우선하세요.

### 스프라이트 아틀라스
- 기능을 기준으로 스프라이트를 아틀라스로 그룹화하세요.
- 목표: 주요 기능당 1개의 아틀라스.
- 아틀라스 크기는 2048x2048 이하로 유지하세요.

### UGUI 월드 스페이스 관련 사항
- 데미지 숫자, 플로팅 텍스트 및 체력 바를 풀링(Pool)하세요.
- 상호작용하지 않는 요소의 `Raycast Target`을 비활성화하세요.
- 동적 요소와 정적 요소를 별도의 Canvas로 분리하세요.

---

## 13. 명명 규칙 참조 (빠른 확인용)

| 항목 | 컨벤션 | 예시 |
|------|-----------|---------|
| ViewModel 클래스 | `{기능}ViewModel` | `InventoryViewModel` |
| View Controller 클래스 | `{기능}View` | `InventoryView` |
| Service 인터페이스 | `I{이름}Service` | `INetworkService` |
| UXML 파일 | `{feature}-view.uxml` (kebab-case) | `inventory-view.uxml` |
| USS 파일 | `{feature}-view.uss` (kebab-case) | `inventory-view.uss` |
| UXML 요소 이름 | BEM `block__element` | `inventory__item-list` |
| USS 클래스 | 수식어가 포함된 BEM | `.inventory__item--selected` |
| UGUI 프리팹 | PascalCase | `DamageText.prefab` |

---

## 14. 신규 UI 기능 체크리스트

- [ ] 프레임워크 결정: UI Toolkit (기본) 또는 UGUI (월드 스페이스 전용)
- [ ] `Scripts/UI/{기능}/` 아래에 UXML 파일 생성
- [ ] 동일한 이름의 USS 파일 생성
- [ ] `ViewModels/{기능}/` 아래에 ViewModel 생성 (UI 종속성이 없는 순수 C#)
- [ ] `Views/{기능}/` 아래에 View Controller 생성 (MonoBehaviour + UIDocument)
- [ ] VContainer 범위(scope)에 ViewModel 등록
- [ ] ReactiveProperty 구독 연결 (Awake에서 바인딩, OnDestroy에서 해제)
- [ ] 모든 UXML 이름 및 USS 클래스에 BEM 명명 규칙 사용
- [ ] 표시되는 모든 텍스트에 현지화(Localization) 키 사용
- [ ] 16:9 및 21:9 비율에서 테스트
- [ ] 리스트를 사용하는 경우 ListView 가상화 검증 (500개 이상의 항목 테스트)

---

## 15. Unity-CLI를 통한 UI Toolkit 요소 검증 방법

`unity-cli screenshot`은 **카메라 출력물만** 캡처합니다 — UI Toolkit은 별도의 오버레이로 렌더링되므로 스크린샷에 **절대 포함되지 않습니다**.

### 요소 속성을 쿼리하려면 `unity-cli exec`를 사용하세요 (Play 모드 필요):

```bash
unity-cli exec --usings "UnityEngine.UIElements" "
var root = GameObject.Find(\"UI\").GetComponent<UIDocument>().rootVisualElement;
var btn = root.Q<Button>(\"main-hud__menu-button\");
var icon = root.Q<VisualElement>(\"main-hud__menu-icon\");
return $\"btn: {btn?.resolvedStyle.width}x{btn?.resolvedStyle.height} pos({btn?.worldBound.x},{btn?.worldBound.y}) bg=rgba({btn?.resolvedStyle.backgroundColor.r},{btn?.resolvedStyle.backgroundColor.g},{btn?.resolvedStyle.backgroundColor.b},{btn?.resolvedStyle.backgroundColor.a}) iconLoaded={icon?.resolvedStyle.backgroundImage.texture != null}\";
"
```

`resolvedStyle`을 통해 다음 속성을 확인하세요: position, size, background-color, background-image, opacity, display, visibility.