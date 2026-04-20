# FS1 클라이언트 UI 개발 가이드

> CLIENT_ARCHITECTURE.md 기반. 전체 맥락은 해당 문서를 먼저 참고하세요.

## 1. UI 흐름 개요

### 핵심 흐름
```
로그인 → 메인(InGame)
```

- **로그인**: 최초 인증 화면
- **메인**: 로그인 후 항상 존재하는 주요 게임플레이 화면
- **메인 UI 흐름** (메뉴, 기능 등): 미정 — 디자인 진행에 따라 결정 예정

### 빌드 타겟
- **모바일** (주요)
- **PC** (Steam)
- 웹 빌드 없음

---

## 2. 해상도 & 화면 설정

### 목표 해상도
- **기준 해상도**: 1920 x 1080 (16:9, 가로모드)
- **방향**: 자동 회전 (Landscape Left + Landscape Right만 허용, Portrait 비활성화)

### PanelSettings 설정 (UI Toolkit)
| 속성 | 값 |
|------|-----|
| Scale Mode | Scale With Screen Size |
| Reference Resolution | 1920 x 1080 |
| Screen Match Mode | Match Width Or Height |
| Match | 0.5 |

모든 UIDocument에서 단일 공유 `PanelSettings` 에셋을 사용. 특별한 오버라이드가 필요한 경우에만 별도 설정.

### 멀티 종횡비 지원
| 종횡비 | 예시 | 비고 |
|--------|------|------|
| 16:9 | 1920x1080 | 주요 타겟 |
| 16:10 | 1920x1200 | 약간의 세로 여유 |
| 21:9 | 2560x1080 | 울트라와이드, 좌우 패딩 추가 |
| 18:9 | 2160x1080 | 모바일 가로모드 |

- USS에서 `flex-grow`, `flex-shrink`, 퍼센트 기반 크기로 반응형 레이아웃 구성
- 핵심 게임플레이 UI는 모든 지원 비율에서 보여야 함
- 최소 16:9과 21:9에서 테스트 필수

### 세이프 에리어
- 노치/컷아웃 기기 고려
- 모바일 플랫폼에서 C#으로 루트 VisualElement에 세이프 에리어 인셋 적용

---

## 3. UI 프레임워크 전략

CLIENT_ARCHITECTURE.md 섹션 7 기준:

| UI 유형 | 프레임워크 | 예시 |
|---------|-----------|------|
| 화면 UI (메뉴, 인벤토리, 상점) | **UI Toolkit** | 영웅 상세, 인벤토리, 우편함 |
| 팝업/모달 | **UI Toolkit** | 확인 다이얼로그, 보상 표시 |
| 월드 스페이스 UI | **UGUI** | 데미지 텍스트, 체력바, 미니맵 |
| 복잡한 애니메이션 UI | **UGUI 또는 커스텀** | 가챠 애니메이션, 카드 뒤집기 |

**규칙**: UI Toolkit이 기본. UGUI는 월드 스페이스 또는 복잡한 애니메이션에만 사용.

---

## 4. 폴더 구조

CLIENT_ARCHITECTURE.md 섹션 2 기준:

```
Assets/Scripts/
├── ViewModels/              # 화면별 ViewModel (순수 C#)
│   ├── Login/
│   └── Main/
├── Views/                   # View Controller (MonoBehaviour)
│   ├── Login/
│   └── Main/
└── UI/                      # UXML + USS 파일
    ├── Login/
    │   ├── login-view.uxml
    │   └── login-view.uss
    ├── Main/
    │   ├── main-view.uxml
    │   └── main-view.uss
    └── Common/              # 공용 컴포넌트 (버튼, 카드, 바)
        ├── common.uss       # 전역 공유 스타일
        ├── popup-base.uxml
        └── list-item.uxml

Assets/
├── Prefabs/
│   └── UI/
│       └── WorldSpace/      # UGUI 프리팹 (데미지 텍스트, 체력바)
└── Resources/
    └── Art/
        └── UI/
            ├── Backgrounds/     # 배경 이미지 (Resources.Load로 로드)
            ├── Icons/           # 아이콘 이미지 (소셜 로그인, 헤더 아이콘)
            ├── Sprites/         # 스프라이트 아틀라스
            └── Fonts/           # 폰트 에셋
```

---

## 5. 네임스페이스 규칙

```csharp
namespace FS1.UI              // UXML/USS 관련 유틸리티
namespace FS1.ViewModels       // 모든 ViewModel
namespace FS1.Views            // 모든 View Controller
namespace FS1.Views.Login      // 로그인 View
namespace FS1.Views.Main     // 메인 View
namespace FS1.ViewModels.Login // 로그인 ViewModel
namespace FS1.ViewModels.Main // 메인 ViewModel
```

---

## 6. MVVM 바인딩 패턴

### View → ViewModel 흐름 (아키텍처 섹션 3)

```
View (UXML + View Controller)
  │  ReactiveProperty 변경 구독
  │  UI 이벤트를 ViewModel 메서드로 전달
  ▼
ViewModel (순수 C#)
  │  Service 호출, ReactiveProperty<T> 업데이트
  ▼
Service / Model
```

**의존성 방향은 엄격히 단방향**: View → ViewModel → Service/Model. 역방향 참조 금지.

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

    // 요소 참조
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
        // ViewModel → View (데이터 바인딩)
        viewModel.Gold.ValueChanged += OnGoldChanged;
        viewModel.Items.ValueChanged += OnItemsChanged;

        // View → ViewModel (사용자 액션)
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
        // ListView 데이터 소스 재구성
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

## 7. UXML & USS 가이드라인

### UXML 구조

```xml
<ui:UXML xmlns:ui="UnityEngine.UIElements">
    <ui:Template name="list-item" src="Common/list-item.uxml" />

    <ui:VisualElement name="inventory" class="screen">
        <!-- 헤더 -->
        <ui:VisualElement name="inventory__header" class="header">
            <ui:Label name="inventory__title" text="Inventory" class="header__title" />
            <ui:Label name="inventory__gold-label" class="header__currency" />
            <ui:Button name="inventory__close-button" class="button--icon button--close" />
        </ui:VisualElement>

        <!-- 콘텐츠 -->
        <ui:VisualElement name="inventory__content" class="content">
            <ui:ListView name="inventory__item-list" class="inventory__list" />
        </ui:VisualElement>
    </ui:VisualElement>
</ui:UXML>
```

### BEM 네이밍 (CSHARP_CONVENTION.md 기준)

```
block-name__element-name--modifier-name
```

| 구성요소 | 예시 |
|----------|------|
| Block | `inventory`, `login-form`, `hero-detail` |
| Element | `inventory__item-list`, `login-form__submit-button` |
| Modifier | `button--primary`, `card--selected`, `panel--hidden` |

- `name` 속성: C# `Q<>()` 쿼리용 — BEM block__element 사용
- `class` 속성: USS 스타일링용 — BEM + modifier 사용
- 시맨틱 이름 사용: `button--confirm` (O), `button--green` (X)

### USS 규칙

```css
/* 파일: inventory-view.uss */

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
- `.uxml` 파일당 하나의 `.uss` 파일 (같은 이름)
- 공유 스타일은 `Common/common.uss`에
- `flex` 레이아웃을 주요 레이아웃 메커니즘으로 사용
- 절대 위치 지양, flex 기반 레이아웃 선호
- 테마 값(색상, 간격, 폰트 크기)에 USS 변수 사용
- 단위: 고정 크기는 `px`, 반응형은 `%`

**USS와 CSS의 차이점** (주의 사항):
- **캡슐/pill 형태**: `border-radius: 9999px` 사용 금지. CSS와 달리 Unity USS는 타원으로 렌더링함. 항상 정확한 `border-radius: height/2` 사용 (예: `height: 72px` → `border-radius: 36px`)
- **`linear-gradient()` 미지원**: USS는 CSS 그라데이션 미지원. C#에서 `Texture2D` 생성 후 `style.backgroundImage`로 적용
- **Button 기본 스타일**: Unity `Button`은 내장 `.unity-button` 스타일(border, background-image)이 있음. `.parent .unity-button { border-width: 0; background-image: none; }`로 리셋 필요
- **`Button` 요소에서 `gap` 신뢰 불가**: flex `Button` 컨테이너의 `gap`이 자식 요소 사이에 제대로 적용되지 않을 수 있음. 대신 자식 요소에 `margin-left` 사용:
  ```css
  /* 피할 것: Button 부모에 gap */
  .my-button { gap: 14px; }

  /* 권장: 자식에 margin */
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

UGUI가 필요한 경우 (월드 스페이스, 복잡한 애니메이션):

### Canvas 설정
- **Render Mode**: World Space
- 관련 카메라 또는 부모 트랜스폼에 연결
- CanvasScaler 불필요 (월드 스페이스는 트랜스폼 기반 스케일링)

### 네이밍
- 프리팹 파일: `PascalCase` (예: `DamageText.prefab`, `HealthBar.prefab`)
- 하이어라키 접두사: `[World] DamageText`

### 규칙
- 모든 텍스트는 TextMeshPro (`TMP_Text`) 사용
- 자주 생성되는 요소 풀링 (데미지 넘버, 플로팅 텍스트)
- UGUI 월드 스페이스 UI에도 비즈니스 로직 포함 금지 — 해당 시 ViewModel을 통해 라우팅

---

## 9. 내비게이션 & 화면 전환

CLIENT_ARCHITECTURE.md 섹션 4 기준:

### 화면 유형
| 유형 | 동작 | 예시 |
|------|------|------|
| Screen | 전체 전환, Push/Pop 스택 | Main → 인벤토리 |
| Popup/Modal | 현재 화면 위 오버레이 | 확인 다이얼로그, 보상 |
| Toast | 논블로킹, 자동 사라짐 | "아이템 획득!" |

### ViewModel에서의 내비게이션

```csharp
// 다른 화면으로 이동
await navigationService.NavigateToAsync<ShopViewModel>(shopCategory);

// 뒤로 가기
await navigationService.GoBackAsync();

// 팝업 표시
await navigationService.ShowPopupAsync<ConfirmViewModel>(confirmData);
```

### 화면 전환 타이밍
- Screen push/pop: 0.25초 ~ 0.35초
- Popup open/close: 0.2초 ~ 0.3초
- Toast show: 0.15초 페이드인, 2초 유지, 0.15초 페이드아웃

### USS 클래스를 통한 전환

```css
/* C#에서 적용/제거하여 전환 트리거 */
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

## 10. ListView & 가상화

UI Toolkit `ListView`는 대량 목록(인벤토리, 상점)을 위한 가상화를 기본 지원.

### 설정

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

### 성능 참고
- 일관된 가상화를 위해 항상 `fixedItemHeight` 설정
- `makeItem` 템플릿은 단순하게 (20개 미만 요소)
- `bindItem`에서 할당 최소화
- 500개 이상 아이템으로 스크롤 성능 테스트

---

## 11. 텍스트 & 로컬라이제이션

### 폰트 전략
- CJK 문자에 Unity 동적 SDF 폰트 렌더링 사용
- 폰트 에셋은 USS 커스텀 속성으로 정의하거나 PanelSettings로 로드
- CJK 렌더링 품질 조기 검증 (아키텍처 섹션 7 참고)

### 로컬라이제이션 준비
- UXML이나 C#에 표시 문자열 하드코딩 금지
- 로컬라이제이션 시스템에 매핑되는 문자열 키 사용
- 텍스트 요소는 크기 유연하게 (텍스트에 고정 너비 지양)

---

## 12. 성능 가이드라인

### UI Toolkit 전용
- 깊은 중첩 지양 (VisualElement 5단계 초과 금지)
- 요소 제거/재추가 대신 `display: none` (USS `.hidden` 클래스) 사용
- 런타임에서 `Q<>()` 호출 최소화 — `Awake()`에서 참조 캐시
- USS 전환은 GPU 가속: opacity/translate/scale에는 C# 트윈보다 USS 전환 선호

### 스프라이트 아틀라스
- 기능별로 스프라이트를 아틀라스로 그룹화
- 목표: 주요 기능당 1개 아틀라스 (Inventory 아틀라스, Shop 아틀라스 등)
- 아틀라스 크기 2048x2048 이하 유지

### UGUI 월드 스페이스 전용
- 데미지 넘버, 플로팅 텍스트, 체력바 풀링
- 비대화형 요소의 `Raycast Target` 비활성화
- 동적, 정적 요소를 다른 Canvas로 분리

---

## 13. 네이밍 레퍼런스 (빠른 참조)

| 항목 | 규칙 | 예시 |
|------|------|------|
| ViewModel 클래스 | `{Feature}ViewModel` | `InventoryViewModel` |
| View Controller 클래스 | `{Feature}View` | `InventoryView` |
| Service 인터페이스 | `I{Name}Service` | `INetworkService` |
| UXML 파일 | `{feature}-view.uxml` (kebab-case) | `inventory-view.uxml` |
| USS 파일 | `{feature}-view.uss` (kebab-case) | `inventory-view.uss` |
| UXML 요소 name | BEM block__element | `inventory__item-list` |
| USS class | BEM + modifier | `.inventory__item--selected` |
| UGUI 프리팹 | PascalCase | `DamageText.prefab` |

---

## 14. 새 UI 기능 체크리스트

- [ ] 프레임워크 결정: UI Toolkit (기본) 또는 UGUI (월드 스페이스만)
- [ ] `Scripts/UI/{Feature}/`에 UXML 생성
- [ ] 같은 이름으로 USS 파일 생성
- [ ] `ViewModels/{Feature}/`에 ViewModel 생성 (순수 C#, UI 의존성 없음)
- [ ] `Views/{Feature}/`에 View Controller 생성 (MonoBehaviour + UIDocument)
- [ ] VContainer 스코프에 ViewModel 등록
- [ ] ReactiveProperty 구독 연결 (Awake에서 바인드, OnDestroy에서 해제)
- [ ] INavigationService에 내비게이션 라우트 추가
- [ ] 모든 UXML name과 USS class에 BEM 네이밍 적용
- [ ] 모든 표시 텍스트에 로컬라이제이션 키 사용
- [ ] 16:9 및 21:9 종횡비에서 테스트
- [ ] 리스트 사용 시 ListView 가상화 검증 (500개 이상 아이템 테스트)

---

## 15. Unity-CLI에서 UI Toolkit 요소 확인하는 방법

`unity-cli screenshot`은 `camera.Render()` → RenderTexture → ReadPixels 방식. **카메라 출력만 캡처**됨. UI Toolkit은 카메라 패스 이후 별도 오버레이로 렌더링되어 **포함되지 않음**.

### UI Toolkit 요소 검증 방법

`unity-cli exec`로 요소 속성을 직접 쿼리 (Play 모드 필요):

```bash
# 요소 위치, 크기, 배경
unity-cli exec --usings "UnityEngine.UIElements" "
var root = GameObject.Find(\"UI\").GetComponent<UIDocument>().rootVisualElement;
var btn = root.Q<Button>(\"main-hud__menu-button\");
var icon = root.Q<VisualElement>(\"main-hud__menu-icon\");
return $\"btn: {btn?.resolvedStyle.width}x{btn?.resolvedStyle.height} pos({btn?.worldBound.x},{btn?.worldBound.y}) bg=rgba({btn?.resolvedStyle.backgroundColor.r},{btn?.resolvedStyle.backgroundColor.g},{btn?.resolvedStyle.backgroundColor.b},{btn?.resolvedStyle.backgroundColor.a}) iconLoaded={icon?.resolvedStyle.backgroundImage.texture != null}\";
"
```

확인 가능 항목: position, size, background-color, background-image, opacity, display, visibility — 모두 `resolvedStyle`로 조회 가능.
