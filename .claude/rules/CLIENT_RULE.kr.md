---
paths:
  - "**/*.cs"
  - "**/*.csx"
  - "**/*.uxml"
  - "**/*.uss"
---

# FS1 클라이언트 아키텍처 & UI 가이드

> 이 파일은 `CLIENT_RULE.md` 의 한국어 참고 번역입니다.
> Claude 는 이 파일을 읽지 않습니다 (사용자 참고용).

## 1. 프로젝트 개요 및 핵심 기술 스택

* **엔진 및 언어**: Unity 6 (C#)
* **아키텍처 패턴**: MVVM (Model - View - ViewModel)
* **DI 컨테이너**: VContainer (코드 생성 기반, 고성능, Unity 6 공식 호환)
* **UI 프레임워크**: Unity UI Toolkit (UXML, USS) + UGUI (월드 스페이스 UI 전용)
* **서버 통신**: `ClientNetwork` 싱글톤을 통한 HTTP/REST API 통신
* **비동기 처리**: UniTask (async/await 기반)
* **정적 데이터 (기획 데이터)**: CMS 파이프라인 — 엑셀에서 C# 코드로 자동 생성 (`FS1.Cms` 네임스페이스)
* **기획/도메인 지식**: NotebookLM을 통해 제공되는 참고 기획 문서

### 빌드 타겟
- **모바일** (기본)
- **PC** (Steam)
- 웹 빌드 없음

---

## 2. 프로젝트 폴더 구조 및 네임스페이스

```
Assets/Scripts/
├── Core/                    # 핵심 인프라
│   ├── DI/                  # VContainer LifetimeScope (ProjectLifetimeScope)
│   ├── Base/                # ViewModelBase, ReactiveProperty<T>
│   └── Utility/             # 헬퍼 클래스 (PlaceholderSprites 등)
├── Models/                  # Store (AccountStore 등) — DI를 통한 서버 데이터 영속성 유지
├── ViewModels/              # 화면별 ViewModel (순수 C#)
│   ├── Login/
│   └── Main/
├── Views/                   # View Controller (MonoBehaviour)
│   ├── Login/
│   └── Main/
├── UI/                      # UXML + USS 파일
│   ├── Login/
│   ├── Main/
│   └── Common/              # 공유 컴포넌트 (버튼, 바, popup-base)
├── Game/                    # 게임플레이 시스템 (World, Player, Camera, Debug)
├── Cms/                     # 기획 데이터 (엑셀 → 자동 생성 테이블 + 수동 CmsProvider)
├── Network/                 # 서버 통신 (ClientNetwork, HTTP 트랜스포트, 프로토콜 DTO)
├── Test/                    # 통합 및 단위 테스트
└── Editor/                  # 에디터 전용 툴 및 임포터

Assets/
├── Prefabs/UI/WorldSpace/   # UGUI 프리팹 (데미지 텍스트, 체력 바)
└── Resources/Art/UI/        # Backgrounds, Icons, Sprites, Fonts
```

### 네임스페이스 컨벤션

```csharp
namespace FS1.UI                  // UXML/USS 관련 유틸리티
namespace FS1.ViewModels          // 모든 ViewModels
namespace FS1.Views               // 모든 View Controllers
namespace FS1.Views.Login         // Login 뷰
namespace FS1.Views.Main          // Main 뷰
namespace FS1.ViewModels.Login    // Login 뷰 모델
namespace FS1.ViewModels.Main     // Main 뷰 모델
```

---

## 3. 아키텍처 상세 (MVVM 기반)

결합도를 낮추고 테스트 용이성을 높이기 위해 엄격한 MVVM 패턴을 따릅니다.

### A. View (UI Toolkit + UGUI)

* **역할**: 사용자에게 데이터를 시각적으로 표시하고 입력을 받습니다. 비즈니스 로직을 절대 포함하지 않습니다.
* **구성 요소**:
    * `UXML` (레이아웃) 및 `USS` (스타일링) — 메뉴, 인벤토리, 상점 등의 화면 UI
    * `UGUI` — 데미지 텍스트, 체력 바, 미니맵 등의 월드 스페이스 UI
    * `View Controller (MonoBehaviour)`: UXML 요소를 쿼리하고, ViewModel의 `ReactiveProperty` 이벤트를 구독하며, UI 이벤트를 ViewModel 메서드로 전달합니다.
    * 인게임 전체 화면 HUD 뷰는 `HudViewBase`를 확장합니다 (Section 7 참조).

### B. ViewModel

* **역할**: View의 상태를 관리하며 Model과 View 사이의 중재자 역할을 합니다.
* **특징**:
    * UI Toolkit 종속성 없이 **순수 C# 클래스**로 작성됩니다.
    * 수명 주기 관리를 위해 `ViewModelBase`를 상속합니다.
    * `ReactiveProperty<T>`를 통해 View 표시에 필요한 데이터를 제공합니다.
    * 서버 요청은 `ClientNetwork.Instance`를 직접 호출합니다. Store는 VContainer 생성자 주입으로 받습니다.

#### ViewModel 수명 주기

```csharp
public abstract class ViewModelBase : IDisposable
{
    public virtual Task InitializeAsync(object parameter = null) => Task.CompletedTask;
    public virtual void OnAppearing() { }
    public virtual void OnDisappearing() { }
    public virtual void Dispose() { }
}
```

#### 데이터 바인딩 (ReactiveProperty)

가벼운 `ReactiveProperty<T>`가 `Core/Base/`에 직접 구현되어 있습니다. 프로젝트 복잡도가 증가하면 R3로 마이그레이션할 수 있습니다.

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

#### View Controller 예시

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

#### ViewModel 예시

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

### C. Model & Service

#### 네트워크 (ClientNetwork)

`ClientNetwork`는 MonoBehaviour 싱글톤입니다. `ClientNetwork.Instance`로 접근합니다. HTTP POST + JSON을 통한 모든 서버 통신, 세션 관리, 이벤트 발행을 처리합니다.

```csharp
var result = await ClientNetwork.Instance.ReqDevLogin(account, password);
if (result.IsSuccess) { /* result.Data */ }
```

응답은 Store 구독을 위해 `NetworkEventBus`를 통해 발행됩니다. 전체 요청/응답 패턴은 `Network/NETWORK_API_GUIDE.md`를 참조하세요.

#### CMS Provider (정적 데이터)

`CmsProvider`는 `ICmsProvider`를 통해 `CmsManager` 정적 호출을 래핑합니다. 자동 생성된 테이블 파일은 수정하지 않습니다.

```csharp
public class CmsProvider : ICmsProvider
{
    public CmsItemRow GetItem(ItemNo no) => CmsManager.GetItem(no);
}
```

#### 도메인 모델

서버 API의 동적 데이터(`*_gen.cs`의 DTO)와 CMS 정적 데이터를 결합합니다. 기존의 타입 안전 ID(`ItemNo`, `FacilityNo` 등)를 그대로 활용합니다.

---

## 4. UI 프레임워크 전략

| UI 유형 | 프레임워크 | 예시 |
|---------|-----------|---------|
| 화면 UI (메뉴, 인벤토리, 상점) | **UI Toolkit** | 영웅 상세, 인벤토리, 우편함 |
| 팝업/모달 | **UI Toolkit** | 확인 다이얼로그, 보상 표시 |
| 월드 스페이스 UI | **UGUI** | 데미지 텍스트, 체력 바, 미니맵 |
| 복잡한 애니메이션 UI | **UGUI 또는 커스텀** | 가챠 애니메이션, 카드 뒤집기 |

**규칙**: UI Toolkit이 기본입니다. UGUI는 월드 스페이스나 무거운 애니메이션 처리에만 사용하세요.

---

## 5. 해상도 및 화면 설정

### 타겟 해상도
- **기준 해상도(Reference Resolution)**: 1920 × 1080 (16:9, 가로 모드)
- **화면 방향**: 자동 회전 (가로 좌/우만 허용, 세로 모드 비활성화)

### PanelSettings 설정 (UI Toolkit)

| 속성 | 값 |
|----------|-------|
| Scale Mode | Scale With Screen Size |
| Reference Resolution | 1920 × 1080 |
| Screen Match Mode | Match Width Or Height |
| Match | 0.5 |

특정 오버라이드가 필요한 경우를 제외하고, 모든 UIDocument에 걸쳐 단일 공유 `PanelSettings` 에셋이 사용됩니다.

### 다중 종횡비 지원

| 화면 비율 | 예시 | 참고 |
|--------------|---------|-------|
| 16:9 | 1920×1080 | 기본 타겟 |
| 16:10 | 1920×1200 | 약간의 세로 영역 추가 |
| 21:9 | 2560×1080 | 울트라 와이드, 양옆 여백 추가 |
| 18:9 | 2160×1080 | 모바일 가로 모드 |

- 반응형 레이아웃을 위해 USS에서 `flex-grow`, `flex-shrink`, `%` 기반 크기 조정을 사용하세요.
- 중요한 게임플레이 UI는 지원되는 모든 비율에서 잘려 보이지 않아야 합니다.
- 최소 16:9 및 21:9 비율에서 테스트하세요.

### 안전 영역 (Safe Area)
- 노치/컷아웃이 있는 기기를 고려하세요.
- 모바일 플랫폼에서는 C#을 통해 루트 VisualElement에 안전 영역 인셋을 적용하세요.

---

## 6. UXML 및 USS 가이드라인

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

### BEM 네이밍 규칙 (UXML/USS)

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
- 프레젠테이션용 이름이 아닌 의미론적 이름을 사용하세요: `button--green` 대신 `button--confirm`.

### USS 컨벤션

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

/* UI/Common/common.uss의 공유 유틸리티 클래스 */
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
- `.uxml` 파일당 하나의 `.uss` 파일 (동일한 이름).
- 공유 스타일은 `UI/Common/common.uss`에 작성합니다.
- `flex` 레이아웃을 기본 메커니즘으로 사용하세요. 팝업/오버레이 외에는 `position: absolute`를 피하세요.
- 테마 값(색상, 간격, 폰트 크기)에는 USS 변수를 사용하세요.
- 단위: 고정 크기에는 `px`, 반응형 크기에는 `%`를 사용하세요.

### USS 변수 (테마)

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

### USS와 CSS의 차이점 및 주의사항 (중요)

- **캡슐/알약 모양**: `border-radius: 9999px`를 사용하지 마세요. USS는 이를 타원으로 렌더링합니다. 항상 정확한 `border-radius: height/2`를 사용하세요 (예: `height: 72px` → `border-radius: 36px`).
- **`linear-gradient()` 지원 안 함**: USS는 CSS 그라데이션을 지원하지 않습니다. C#에서 생성한 `Texture2D`를 `style.backgroundImage`를 통해 적용하세요.
- **버튼 기본값**: Unity의 `Button`에는 내장된 `.unity-button` 스타일이 있습니다. `.parent .unity-button { border-width: 0; background-image: none; }`으로 오버라이드하세요.
- **`Button` 요소에서 `gap`의 불안정성**: 대신 자식 요소에 `margin-left`를 사용하세요.

---

## 7. 네비게이션

### 씬(Scene) 레벨 네비게이션
씬 흐름: **Bootstrap → Login → Main**. 씬 전환은 `SceneManager.LoadScene()`을 사용합니다.

### 인게임 HUD 관리 (HudManager)

단일 씬 내에서 전체 화면 HUD 뷰의 전환을 관리합니다.

```csharp
// Core/Navigation/HudManager.cs
public sealed class HudManager : MonoBehaviour
{
    public void SetRoot(HudViewBase root);           // 시작 시 루트 HUD에 의해 호출됨
    public void NavigateTo(HudViewBase target);      // 현재 HUD를 푸시하고, 대상을 표시함
    public bool GoBack();                            // 스택을 팝(pop)하고 숏컷 복원
    public bool HandleBackButton();                  // 먼저 OnBackRequested 호출 후, GoBack 처리
    public void ForceCloseAll();                     // 루트로 초기화 (세션 만료 등)
    public bool CanGoBack { get; }
}
```

상호 이동 가능한 모든 HUD 뷰는 `HudViewBase`를 확장합니다:
- `OnEnterHud(object shortcut)` — 숏컷에서 상태 복원 (`null` = 최초 진입)
- `OnLeaveHud()` — 상태 보존을 위한 숏컷 반환
- `OnBackRequested()` — 뒤로 가기 이벤트를 내부적으로 소비하려면 `true` 반환 (예: 하위 패널 닫기)
- 가시성은 `rootVisualElement.style.display`를 통해 관리됩니다 (`SetActive` 사용 금지)

### 팝업 시스템 (PopupManager)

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

모든 팝업 뷰는 `PopupViewBase`를 확장합니다:
- UXML: 루트의 첫 번째 자식은 `<block>__backdrop` (클릭 → 닫기), 백드롭의 첫 번째 자식은 `<block>__panel` (StopPropagation).
- `PopupViewBase`는 `root.ElementAt(0)`과 `backdrop.ElementAt(0)`을 통해 백드롭과 패널을 찾습니다 — 기본 클래스에 이름 결합이 발생하지 않습니다.
- `OpenPopup()` — 표시 및 등록. `RequestClose()` — 닫기 및 등록 해제.
- `OpenPopupAsync()` — 확인 다이얼로그를 위해 `Task<bool>` 반환. `SetResult(bool)` — 팝업 내부에서 Task 결과 처리.

**USS 요구사항**: `.popup__backdrop`은 반드시 `position: absolute; left: 0; right: 0; top: 0; bottom: 0;`을 사용해야 합니다.

#### 팝업 UXML 구조

```xml
<!-- backdrop은 항상 UXML 루트의 첫 번째 자식 -->
<ui:VisualElement name="my-popup__backdrop" class="popup__backdrop">
    <!-- panel은 항상 backdrop의 첫 번째 자식 -->
    <ui:VisualElement name="my-popup__panel" class="my-popup__panel">
        ...
    </ui:VisualElement>
</ui:VisualElement>
```

### 뒤로 가기 버튼 우선순위 (MainView.Update 내부)

```
1. PopupManager.HandleBackButton()   → 최상단 팝업 닫기
2. HudManager.HandleBackButton()     → OnBackRequested() 호출 후 GoBack()
3. viewModel.ToggleMenu()            → 기본 동작
```

### 화면 전환 타이밍

| 전환 종류 | 시간 |
|------------|----------|
| 화면 Push/Pop | 0.25s – 0.35s |
| 팝업 열기/닫기 | 0.2s – 0.3s |
| 토스트 (페이드인 / 유지 / 페이드아웃) | 0.15s / 2s / 0.15s |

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

---

## 8. UGUI (월드 스페이스 UI 전용)

### 캔버스 설정
- **렌더 모드(Render Mode)**: World Space
- CanvasScaler가 필요하지 않습니다 (월드 스페이스 크기 조정은 트랜스폼 기반입니다).

### 규칙
- 모든 텍스트는 TextMeshPro (`TMP_Text`)를 사용합니다.
- 자주 생성되는 요소(데미지 숫자, 플로팅 텍스트, 체력 바)는 풀링(Pool)하세요.
- 상호작용하지 않는 요소의 `Raycast Target`을 비활성화하세요.
- 동적 요소와 정적 요소를 별도의 Canvas로 분리하세요.
- 비즈니스 로직이 있는 경우 ViewModel을 거쳐 라우팅하세요.

### 명명 규칙
- 프리팹 파일: `PascalCase` (예: `DamageText.prefab`).
- 계층 구조 접두사: `[World] DamageText`.

---

## 9. 전역 상태 관리

Store는 VContainer를 통해 싱글톤으로 등록된 순수 C# 클래스입니다 — MonoBehaviour가 아닙니다.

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

`ProjectLifetimeScope`에 등록:
```csharp
builder.Register<AccountStore>(Lifetime.Singleton);
```

---

## 10. 에러 처리 전략

```
서버 응답 에러 → EErrorHandle에 따른 분기:
  ├─ None:  무시 (ViewModel에서 직접 처리)
  ├─ Toast: UI 토스트 메시지 표시 (논블로킹)
  ├─ Close: 현재 화면 닫기 + 에러 표시
  └─ Login: LoginScene으로 강제 이동 + 재연결

네트워크 에러 → 별도 처리:
  ├─ Timeout:    재시도 팝업 표시
  ├─ NoNetwork:  오프라인 알림 + 재연결 대기
  └─ InvalidToken: 자동 재로그인 흐름 수행
```

---

## 11. 씬 관리 전략

| 씬 (Scene) | 역할 |
|-------|------|
| Bootstrap | DI 컨테이너 초기화, CMS 로드, 인증 확인 |
| Login | 인증 화면 (ID/비밀번호, 소셜 로그인 등) |
| Main | 메인 게임플레이 씬. 모든 UI는 게임 월드 위에 오버레이됩니다 (Additive 로딩). 별도의 로비 화면은 존재하지 않으며, 게임 월드 자체가 메인 허브입니다. |

---

## 12. 성능 가이드라인

### UI Toolkit 관련 사항
- 깊은 중첩을 피하세요 (VisualElement 5단계 이하).
- 요소를 제거/다시 추가하는 대신 `display: none` (USS `.hidden` 클래스)을 사용하세요.
- 런타임 시 `Q<>()` 호출을 최소화하세요 — `Awake()`에서 참조를 캐시하세요.
- USS 전환(transition)은 GPU 가속을 받습니다: 불투명도/이동/비율 조정에 C# 트윈(tween)보다 USS 전환을 우선하세요.

### ListView 가상화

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

- 일관된 가상화를 위해 항상 `fixedItemHeight`를 설정하세요.
- `makeItem` 템플릿을 단순하게 유지하세요 (요소 20개 미만).
- `bindItem`에서의 메모리 할당을 최소화하세요.
- 500개 이상의 항목으로 스크롤 성능을 테스트하세요.

### 스프라이트 아틀라스
- 기능을 기준으로 스프라이트를 아틀라스로 그룹화하세요.
- 목표: 주요 기능당 1개의 아틀라스.
- 아틀라스 크기는 2048 × 2048 이하로 유지하세요.

### UGUI 월드 스페이스 관련 사항
- 데미지 숫자, 플로팅 텍스트, 체력 바를 풀링(Pool)하세요.
- 상호작용하지 않는 요소의 `Raycast Target`을 비활성화하세요.
- 동적 요소와 정적 요소를 별도의 Canvas로 분리하세요.

---

## 13. 텍스트 및 현지화 (Localization)

- CJK(한중일) 문자를 위해 Unity의 동적 SDF 폰트 렌더링을 사용하세요.
- UXML이나 C#에 표시할 문자열을 절대 하드코딩하지 마세요.
- 텍스트 요소의 크기를 유연하게 유지하세요 (텍스트에 고정 너비를 피하세요).

---

## 14. 뷰 모드 정책

클라이언트는 두 가지 뷰 모드(`GameConfig.ViewMode`)를 지원합니다: `TopDown`(탑다운) 및 `QuarterView`(쿼터뷰).

- **TopDown**: 유지 보수 목적으로만 수행됩니다 — 퇴행(Regression)이 발생하면 수정하되, TopDown 전용의 신규 기능은 추가하지 마세요.
- **QuarterView** (아이소메트릭 다이아몬드 그리드, 2:1 비율): **앞으로 진행되는 모든 신규 개발은 이 모드를 기본 뷰로 타겟팅합니다**.

### 규칙
- 새로운 스포너/배치/충돌 시스템을 추가할 때는 `Grid.CellToWorld()`를 사용하세요 — 맵 좌표 변환 수학을 절대 하드코딩하지 마세요.
- 방향에 의존하는 입력 처리를 추가할 때는 화면의 45° 대각선이 아닌 아이소메트릭 그리드 축에 맞추세요 (`PlayerController.ApplyViewRemapping` 참고).
- 시설 및 캐릭터의 스프라이트/아트는 아이소메트릭(쿼터뷰) 구도를 타겟으로 제작되어야 합니다.

---

## 15. AI 에이전트를 위한 코딩 규칙

1. **정적 데이터(CMS) 수정 금지**: `Cms.cs`, `Const.cs`, `Enum.cs`와 같이 자동 생성된 파일을 절대 수정하지 마세요. 데이터는 오직 `ICmsProvider`를 통해서만 액세스합니다.
2. **의존성 규칙**: View → ViewModel → Model (단방향). 역참조는 불가능합니다. Service 간 직접적인 의존성도 피합니다.
3. **비동기 처리**: Network Service 및 ViewModel의 API 호출 메서드는 `async Task` 또는 `UniTask`를 사용합니다. 화면 종료 시 요청을 취소할 수 있도록 `CancellationToken`을 전달합니다.
4. **네트워크 접근**: ViewModel은 `ClientNetwork.Instance`를 직접 호출합니다. `INetworkService` 또는 `INavigationService`를 생성하지 마세요 — 이 인터페이스들은 아직 존재하지 않습니다 (Section 19 참조).
5. **블록 범위 네임스페이스만 사용**: Unity는 C# 9.0을 타겟으로 하므로 파일 범위 네임스페이스(`namespace X;`)를 절대 사용하지 마세요.

---

## 16. 명명 규칙 참조 (빠른 확인용)

| 항목 | 컨벤션 | 예시 |
|------|-----------|---------|
| ViewModel 클래스 | `{기능}ViewModel` | `InventoryViewModel` |
| View Controller 클래스 | `{기능}View` | `InventoryView` |
| UXML 파일 | `{feature}-view.uxml` (kebab-case) | `inventory-view.uxml` |
| USS 파일 | `{feature}-view.uss` (kebab-case) | `inventory-view.uss` |
| UXML 요소 이름 | BEM `block__element` | `inventory__item-list` |
| USS 클래스 | 수식어가 포함된 BEM | `.inventory__item--selected` |
| UGUI 프리팹 | PascalCase | `DamageText.prefab` |

---

## 17. 단계별 구현 파이프라인

| 단계 | 내용 | 세부 정보 |
|------|---------|---------|
| **0** | **인프라 설정** | VContainer 설치, ReactiveProperty, ViewModelBase, ProjectLifetimeScope, 폴더 구조 |
| **1** | 데이터 레이어 정의 | API DTO 확인(기존 자동 생성된 것 사용), `Models/`에 Store 추가, LifetimeScope에 등록 |
| **2** | ViewModel 구현 | 생성자를 통해 Store 주입, `ClientNetwork.Instance`로 네트워크 호출, 상태 속성(ReactiveProperty), View를 위한 이벤트 정의 |
| **3** | View 레이어 구현 | UXML 구조 생성 및 USS 스타일링 |
| **4** | View Controller 구현 및 바인딩 | UXML 로딩, `Awake()`에서 VisualElement 쿼리, ReactiveProperty 구독, `OnDestroy()`에서 해제 |
| **5** | 네비게이션 연결 | SceneManager를 통한 씬 간 이동; HudManager + HudViewBase를 통한 인게임 HUD 네비게이션; PopupManager + PopupViewBase를 통한 팝업 |
| **6** | 통합 테스트 | E2E 흐름 검증, 에러 시나리오 테스트, 에디터 스모크 테스트 |

---

## 18. 신규 UI 기능 체크리스트

- [ ] 프레임워크 결정: UI Toolkit (기본) 또는 UGUI (월드 스페이스 전용)
- [ ] `UI/{기능}/` 아래에 UXML 파일 생성
- [ ] 동일한 이름의 USS 파일 생성
- [ ] `ViewModels/{기능}/` 아래에 ViewModel 생성 (UI 종속성이 없는 순수 C#)
- [ ] `Views/{기능}/` 아래에 View Controller 생성 (MonoBehaviour + UIDocument)
- [ ] VContainer 범위(scope)에 ViewModel 등록
- [ ] `Awake()`에서 바인딩, `OnDestroy()`에서 해제
- [ ] 모든 UXML 이름 및 USS 클래스에 BEM 명명 규칙 사용
- [ ] 표시되는 모든 텍스트에 현지화(Localization) 키 사용
- [ ] 16:9 및 21:9 비율에서 테스트
- [ ] 리스트를 사용하는 경우 ListView 가상화 검증 (500개 이상의 항목 테스트)

---

## 19. Unity-CLI를 통한 UI Toolkit 요소 검증 방법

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

---

## 20. 향후 아키텍처 발전 방향

### Service 레이어 (`Services/`)

**도입 시기:** ViewModel 단위 테스트에서 네트워크 호출을 모킹(mock)해야 하거나, 두 번째 트랜스포트 계층이 추가될 때.

**내용:** `INetworkService` (ClientNetwork 래핑), `INavigationService`, `Services/Resource/`. 참고: `ICmsProvider`는 이미 존재합니다.

**현재 도입하지 않은 이유:** ViewModel이 아직 소수이며, `ClientNetwork.Instance`가 단순하고 충분합니다.

### Result\<T\> 에러 패턴

**도입 시기:** 여러 API 엔드포인트에서 재시도 로직을 포함한 일관된 에러 처리가 필요해질 때.

**현재 도입하지 않은 이유:** 현재의 `NetworkResponse<T>` 구조(`IsSuccess`/`ErrorData`)로 기존 요구사항을 충분히 커버할 수 있기 때문입니다.
