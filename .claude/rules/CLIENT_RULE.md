---
paths:
  - "**/*.cs"
  - "**/*.csx"
  - "**/*.uxml"
  - "**/*.uss"
---

# FS1 클라이언트 아키텍처 및 UI 가이드

> FS1 Unity 클라이언트를 위한 단일 진실 공급원(Single source of truth)입니다. 아키텍처, 패턴 또는 UI 규칙이 변경될 때마다 업데이트하세요.

## 1. 프로젝트 개요

* **엔진**: Unity 6 (C#)
* **아키텍처**: MVVM (Model - View - ViewModel)
* **DI**: VContainer (코드 생성 기반)
* **UI**: UI Toolkit (UXML/USS) + UGUI (월드 스페이스 전용)
* **서버**: `ClientNetwork` 싱글톤을 통한 HTTP/REST (`UnityWebRequest` + Newtonsoft.Json)
* **비동기**: 표준 `async/await` (UniTask는 사용하지 않음)
* **정적 데이터**: CMS 파이프라인 (Excel → 자동 생성된 `FS1.Cms.*`)

---

## 2. 폴더 구조

```
Assets/Scripts/
├── Core/             # ViewModelBase, ReactiveProperty, DI 스코프, HudManager, PopupManager
│   BootstrapController.cs
├── Models/           # 스토어 (AccountStore, FacilityStore 등) — DI 싱글톤
├── ViewModels/       # 화면별 ViewModels (순수 C#)
├── Views/            # 뷰 컨트롤러 (MonoBehaviour + UIDocument)
├── UI/               # UXML + USS (기능별; 공통은 Common/)
├── Game/             # 게임플레이 시스템 (World, Player, Camera, Debug)
├── Cms/              # 자동 생성된 테이블 + 수동 CmsProvider/CmsEx
├── Network/          # ClientNetwork, 트랜스포트, 프로토콜 DTO
├── Test/             # 통합 + 단위 테스트
└── Editor/           # 에디터 툴, 임포터
```

---

## 3. MVVM 아키텍처

결합도를 낮추고 테스트 용이성을 높이기 위한 엄격한 MVVM을 사용합니다.

**View** (뷰 컨트롤러, MonoBehaviour) — UIDocument 소유자. `Awake()`에서 요소를 쿼리하고 ViewModel의 `ReactiveProperty`를 구독합니다. `OnDestroy()`에서 구독을 해제하고 ViewModel을 정리(dispose)합니다. 비즈니스 로직은 **절대** 포함하지 않습니다.

**ViewModel** (순수 C#, `ViewModelBase` 상속) — `ReactiveProperty<T>`를 통해 상태를 노출하고, 서버 요청을 위해 `ClientNetwork.Instance`를 호출하며, 생성자 주입을 통해 Store를 받습니다. UI Toolkit 의존성이 **없습니다**.

**Model** — 서버 DTO (`*_gen.cs`) + CMS 정적 데이터 + Store (`Models/` 내).

### 수명 주기 훅 (`ViewModelBase` 내)
`InitializeAsync(object parameter)`, `OnAppearing()`, `OnDisappearing()`, `Dispose()`.

### 데이터 바인딩 — `ReactiveProperty<T>`
`Core/Base/`의 가벼운 구현체. `Value` setter는 값이 다를 때만 `ValueChanged`를 발생시킵니다. `Dispose()`는 구독자를 지웁니다. 복잡성이 증가하면 R3로 마이그레이션하세요.

### 네트워크 접근
ViewModel은 `ClientNetwork.Instance`를 직접 호출합니다:
```csharp
var result = await ClientNetwork.Instance.ReqDevLogin(account, password);
if (result.IsSuccess) { /* result.Data */ }
```
응답은 Store 구독을 위해 `NetworkEventBus`를 통해서도 발행됩니다. `Network/NETWORK_API_GUIDE.md`를 참조하세요.

### CMS 접근
`ICmsProvider` (또는 `CmsEx`)를 사용하세요 — 자동 생성된 테이블을 절대 수정하지 마세요. 타입 안정성이 있는 ID(`ItemNo`, `FacilityNo`)를 그대로 사용합니다.

---

## 4. UI 프레임워크 전략

| UI 유형 | 프레임워크 |
|---------|-----------|
| 화면 UI (메뉴, 인벤토리, 상점), 팝업 | **UI Toolkit** (기본값) |
| 월드 스페이스 UI (데미지 텍스트, 체력 바) | **UGUI** |
| 무거운 애니메이션 UI (가챠, 카드 뒤집기) | UGUI 또는 커스텀 |

---

## 5. 해상도 및 화면 설정

- **기준 해상도**: 1920×1080 (16:9, 가로 모드). 가로 모드 자동 회전만 허용; 세로 모드 비활성화.
- **세이프 에어리어**: 모바일에서는 루트 VisualElement에 inset을 적용합니다.

### PanelSettings (UI Toolkit)
| 속성 | 값 |
|---|---|
| Scale Mode | Scale With Screen Size |
| Reference Resolution | 1920 × 1080 |
| Screen Match Mode | Match Width Or Height |
| Match | 0.5 |

특정 오버라이드가 없는 한 모든 UIDocument에 걸쳐 단일 공유 `PanelSettings` 에셋을 사용합니다.

### 다중 화면 비율 지원
| 비율 | 예시 | 참고 |
|---|---|---|
| 16:9 | 1920×1080 | 기본 타겟 |
| 16:10 | 1920×1200 | 세로로 약간 더 김 |
| 21:9 | 2560×1080 | 울트라 와이드 — 측면 여백 추가 |
| 18:9 | 2160×1080 | 모바일 가로 모드 |

`flex-grow`, `flex-shrink` 및 `%` 기반 크기 조정을 사용하세요. 중요한 게임플레이 UI는 지원되는 모든 비율에서 보여야 합니다. 최소 16:9 및 21:9에서 테스트하세요.

---

## 6. UXML 및 USS 가이드라인

### UXML — 최소 예시
```xml
<ui:UXML xmlns:ui="UnityEngine.UIElements">
    <ui:VisualElement name="inventory" class="screen">
        <ui:VisualElement name="inventory__header" class="header">
            <ui:Label name="inventory__title" text="Inventory" class="header__title" />
        </ui:VisualElement>
    </ui:VisualElement>
</ui:UXML>
```

네이밍 규칙: `CSHARP_CONVENTION.md`의 "UI Toolkit Naming (UXML/USS)" 참조 — BEM `block__element--modifier`.
- `name` 속성 → BEM `block__element` (`Q<>()`에서 사용).
- `class` 속성 → 수식어가 포함된 BEM (USS에서 사용).

### USS 규칙
- 일치하는 `.uxml`당 하나의 `.uss` 파일 (이름 동일). 공통 스타일은 `UI/Common/common.uss`에.
- `flex` 레이아웃 선호; 팝업/오버레이를 제외하고 `position: absolute` 사용 피하기.
- 테마 토큰(색상, 간격, 폰트 크기, 반경)에는 USS 변수 사용.
- 단위: `px` 고정, `%` 반응형.

### USS 변수 (테마 토큰, `UI/Common/common.uss`에 정의됨)
`--color-primary/secondary/bg/text/text-dim`, `--font-size-s/m/l/xl`, `--spacing-s/m/l/xl`, `--radius-s/m/l`.

### USS vs CSS 주의사항
- **캡슐**: `border-radius: 9999px`를 사용하지 마세요 (타원으로 렌더링됨). 정확한 `border-radius: height/2`를 사용하세요.
- **`linear-gradient()` 지원 안 함**: USS는 그라데이션을 지원하지 않습니다. `style.backgroundImage`를 통해 `Texture2D`를 적용하세요.
- **버튼 기본값**: 스타일 재정의 시 `.unity-button { border-width: 0; background-image: none; }`으로 초기화하세요.
- **`Button`에서 `gap` 불안정**: 대신 자식 요소에 `margin-left`를 사용하세요.

---

## 7. 내비게이션 (Navigation)

### 씬 흐름
**Bootstrap → Login → Island ↔ Ocean**. 씬 전환 시 `SceneManager.LoadScene()`을 사용합니다.

### 씬 내부 HUD (`HudManager`)
전체 화면 HUD 전환을 관리합니다.
```csharp
public sealed class HudManager : MonoBehaviour
{
    public void SetRoot(HudViewBase root);          // 루트 HUD가 Start 시 호출
    public void NavigateTo(HudViewBase target);     // 현재를 푸시하고, 대상을 표시
    public bool GoBack();                           // 스택을 팝하고, 숏컷 복원
    public bool HandleBackButton();                 // OnBackRequested 먼저, 그다음 GoBack
    public void ForceCloseAll();                    // 루트로 초기화
    public bool CanGoBack { get; }
}
```

탐색 가능한 모든 HUD 뷰는 `HudViewBase`를 상속합니다. 훅 재정의:
- `OnEnterHud(object shortcut)` — 상태 복원 (`null` = 새로 진입).
- `OnLeaveHud()` — 상태 보존을 위한 숏컷 반환.
- `OnBackRequested()` — 내부적으로 뒤로 가기를 소비하려면 `true` 반환 (예: 하위 패널 닫기).
- `OnLocaleChanged()` — CMS 텍스트 파생 UI 새로고침 (베이스가 자동 실행; 섹션 13 참조).

가시성은 `rootVisualElement.style.display`를 통해 관리됩니다 (`SetActive`가 아님).

### 팝업 (`PopupManager`)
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

모든 팝업 뷰는 `PopupViewBase`를 상속합니다:
- UXML: 루트의 첫 번째 자식은 `<block>__backdrop` (클릭 → 닫힘); 배경(backdrop)의 첫 번째 자식은 `<block>__panel` (이벤트 전파 중단, StopPropagation)입니다.
- `root`/`backdrop`/`panel`은 첫 번째 `OpenPopup()` 호출 시 지연 탐색(lazy locate)됩니다 (UIDocument의 `rootVisualElement`는 `Awake` 이후 `OnEnable`에서 설정됨).
- `OpenPopup()` 표시 및 등록; `RequestClose()` 닫기 및 등록 해제.
- `OpenPopupAsync()` 확인 다이얼로그를 위한 `Task<bool>` 반환 (`SetResult(bool)`이 해결함).
- `OnLocaleChanged()` 팝업이 열려 있는 동안에만 실행됩니다.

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

**팝업 인스턴스화**: 팝업은 **프리팹**이며, 첫 사용 시 지연 인스턴스화되고 캐시됩니다. **부모 인자 없이** 씬 루트에 `Instantiate(prefab)`를 호출하세요 — 부모를 지정하면 UIDocument 높이가 0이 되어 보이지 않습니다.

```csharp
[SerializeField] private MyPopupView myPopupViewPrefab;
private MyPopupView myPopupViewInstance;
private void OnSomethingClicked()
{
    if (myPopupViewInstance == null) myPopupViewInstance = Instantiate(myPopupViewPrefab);
    myPopupViewInstance.OpenPopup();
}
```

USS: `.popup__backdrop`은 화면을 채우기 위해 `position: absolute; left/right/top/bottom: 0;`를 사용해야 합니다.

### 뒤로 가기 버튼 우선순위 (MainView.Update 내)
1. `PopupManager.HandleBackButton()` → 최상단 팝업 닫기
2. `HudManager.HandleBackButton()` → `OnBackRequested()` 실행 후 `GoBack()`
3. `viewModel.ToggleMenu()` → 기본 동작

### 전환 타이밍
화면 푸시/팝: 0.25–0.35s. 팝업 열기/닫기: 0.2–0.3s. 토스트: 0.15s / 2s / 0.15s.

### USS 클래스를 통한 전환 (GPU 가속)
```css
.screen--entering { opacity: 0; translate: 50px 0;
    transition: opacity 0.3s ease-out, translate 0.3s ease-out; }
.screen--visible  { opacity: 1; translate: 0 0; }
.screen--exiting  { opacity: 0; translate: -50px 0;
    transition: opacity 0.2s ease-in, translate 0.2s ease-in; }
```

---

## 8. UGUI (월드 스페이스)

- 렌더 모드: World Space (CanvasScaler 없음 — transform 기반 스케일링).
- 텍스트는 TextMeshPro (`TMP_Text`)를 사용합니다.
- 데미지 숫자, 플로팅 텍스트, 체력 바를 풀링(Pool)하세요.
- 상호작용하지 않는 요소는 `Raycast Target`을 비활성화하세요.
- 동적 요소와 정적 요소는 다른 캔버스로 분리하세요.
- 비즈니스 로직이 포함된 경우 ViewModel을 거치도록 라우팅하세요.
- 프리팹 파일: PascalCase. 계층 구조 접두사: `[World] DamageText`.

---

## 9. 전역 상태 (Stores)

Store는 VContainer 싱글톤으로 등록된 순수 C# 클래스입니다 (MonoBehaviour가 아님). `ClientNetwork` 이벤트를 구독하여 서버 상태를 메모리 내 캐시에 미러링합니다.

```csharp
public class AccountStore
{
    public Login LoginData { get; private set; }
    public bool IsLoggedIn => LoginData != null;
    public AccountStore(ClientNetwork net)
    {
        net.On<Login>(HandleLogin);
        net.OnSessionExpired += HandleSessionExpired;
    }
}
// ProjectLifetimeScope 내:
builder.Register<AccountStore>(Lifetime.Singleton);
```

---

## 10. 에러 처리

```
서버 응답 에러 (EErrorHandle):
  None  → 무시 (ViewModel이 처리)
  Toast → 토스트 (비차단형)
  Close → 현재 화면 닫기 + 에러 표시
  Login → LoginScene 강제 이동 + 재연결

네트워크 에러:
  Timeout      → 재시도 팝업
  NoNetwork    → 오프라인 알림 + 대기
  InvalidToken → 자동 재로그인
```

---

## 11. 씬 (Scenes)

| 씬 | 역할 |
|-------|------|
| Bootstrap | DI 초기화, CMS 로드, 인증 확인 |
| Login | 인증 |
| Island | 주요 정착지 씬. 메인 HUD (`MainView` + `TopBarView`)는 DontDestroyOnLoad를 통해 씬 전환 간 유지됨. ConstructButton + OceanButton 표시. |
| Ocean | 월드 맵 해상 씬. IslandButton만 있는 공유 HUD (Construct/Ocean 숨김); IslandButton은 IslandScene으로 돌아감. |

---

## 12. 성능

### UI Toolkit
- 깊은 중첩 방지 (>5 단계).
- 요소 제거/재추가 대신 `display: none` / `.hidden` 사용.
- `Awake()`에서 `Q<>()` 결과를 캐시.
- 불투명도/이동/비율 조정에 C# 트윈보다 USS 트랜지션 선호 (GPU).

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
- 일관된 가상화를 위해 항상 `fixedItemHeight` 설정.
- `makeItem` 템플릿을 단순하게 유지 (<20 요소).
- `bindItem`에서 할당 최소화.
- 500개 이상 항목에서 스크롤 테스트.

### 스프라이트 아틀라스
- 기능별 그룹화 (주요 기능당 1개의 아틀라스). 최대 2048×2048.

### UGUI 월드 스페이스
- 스폰된 UI 풀링. 비상호작용 요소의 `Raycast Target` 비활성화. 동적/정적을 별도의 캔버스로 분리.

---

## 13. 텍스트 및 현지화 (Text & Localization)

### 일반
- CJK용 Unity 동적 SDF 사용.
- UXML 또는 C#에 표시 문자열 하드코딩 금지.
- 텍스트 요소를 유연한 크기로 유지.

### 두 가지 시스템 (하이브리드)

| 텍스트 소스 | 시스템 | 이유 |
|---|---|---|
| **CMS 데이터** (아이템 이름, 설명, enum_text 등) | `CmsLocalization` (커스텀) | 계산된 속성에 대한 동기 API; 행 기반 키; 수천 개의 항목 — 메모리 효율적 |
| **정적 UI 텍스트** (버튼 라벨, 다이얼로그, "확인"/"취소") | `LocalizedString` (Unity 공식) | 기획자 친화적인 인스펙터 바인딩; 로케일 변경 시 자동 새로고침 |

두 시스템 모두 동일한 `LocalizationSettings` / 로케일을 공유합니다.

### A. CMS 텍스트 — 사용법

`type: text` 또는 `type: text.array`를 갖는 스키마 필드의 경우, 코드 생성이 로케일을 인식하는 접근자를 자동으로 생성합니다:

- **단일 텍스트** (`type: text`): `row.Name` 속성 사용 — 현지화된 텍스트 반환. 원시 한국어 소스는 `row.NameSource`에 있습니다 (직접 사용 금지).
- **배열 텍스트** (`type: text.array`): 헬퍼 `row.GetLocalizedTexts(index)` 사용. 원시 `List<string>`은 `row.Texts`에 있습니다 (소스가 필요한 경우에만 사용).

열거형 표시 문자열을 위한 편의 헬퍼:
```csharp
string label = CmsEx.GetLocalizedEnumText(nameof(EConstructCategory), (int)cat);
```

**잘못된 패턴**:
```csharp
label.text = item.NameSource;             // ❌ 현지화 우회
label.text = enumTextRow.Texts[index];    // ❌ 원본 KO
private string cached = item.Name;        // ❌ 로케일 변경 시 이전 데이터 유지
```

**로케일 변경 새로고침 — 기본 클래스 자동 처리**: `HudViewBase`와 `PopupViewBase`는 `CmsLocalization.LocaleChanged`를 자동으로 구독합니다. 파생 뷰는 `OnLocaleChanged()`를 재정의하기만 하면 됩니다:
```csharp
protected override void OnLocaleChanged()
{
    nameLabel.text = item.Name;
    PopulateCategories();   // CMS 텍스트를 사용하는 UI 다시 렌더링
}
```
- `HudViewBase.OnLocaleChanged`는 HUD 가시성과 관계없이 발생합니다.
- `PopupViewBase.OnLocaleChanged`는 팝업이 열려 있는 동안에만 발생합니다.
- 컨텍스트 ID를 받는 팝업의 경우, `OpenPopup(...)`에 저장하고 `OnLocaleChanged` 내부에서 ViewModel을 다시 초기화하세요. `ProductionPopupView` 참조.

### B. 정적 UI 텍스트 — 사용법

`LocalizedString`용 (예: `CommonUI` 테이블의 `Loc_Storage`):

**코드 바인딩** (UI Toolkit):
```csharp
[SerializeField] private LocalizedString confirmLabel; // Inspector → CommonUI / common.confirm

void OnEnable()  => confirmLabel.StringChanged += OnConfirmChanged;
void OnDisable() => confirmLabel.StringChanged -= OnConfirmChanged;
private void OnConfirmChanged(string value) => button.text = value;
```
`StringChanged`는 구독 시점과 매 로케일 변경 시 발생합니다.

**UGUI 바인딩**: `LocalizeStringEvent` 컴포넌트 추가, 인스펙터에서 테이블+항목 선택, `OnUpdateString`을 `Text.SetText`에 연결. 코드 필요 없음.

**단발성 조회** (로그, 비 UI):
```csharp
string msg = LocalizationSettings.StringDatabase.GetLocalizedString("CommonUI", "common.confirm");
```

### C. 로케일 전환

```csharp
LocalizationSettings.SelectedLocale = LocalizationSettings.AvailableLocales.GetLocale("en"); // 또는 "ko"
```
이것은 `LocalizedString.StringChanged`, `LocalizeStringEvent`, `CmsLocalization.LocaleChanged`를 발생시킵니다.

---

## 14. 뷰 모드 정책

**활성 모드: TopDown** (직사각형 그리드, `cellSize (1,1,0)`). 모든 신규 개발은 이것을 타겟으로 합니다. **QuarterView** (아이소메트릭 `*QV.cs` + `MainSceneQV.unity`)는 `[System.Obsolete]`로 표시된 동결 아카이브입니다 — 확장하지 마세요.

- `Grid.CellToWorld()` 사용 — 셀-월드 변환 수학을 하드코딩하지 마세요.
- 타일 좌표는 직사각형입니다 (x=오른쪽, y=위쪽). `WorldToCell()`은 수평 이동 시 일관된 X를 반환해야 합니다.
- 스프라이트/아트는 탑다운 직교(orthographic)를 타겟으로 합니다.
- QV가 아닌 코드에 있는 `Iso`/`iso` 네이밍을 `Flat`/`Rect`로 교체하세요.

---

## 15. AI 에이전트를 위한 코딩 규칙

1. **CMS 자동 생성 파일 수정 금지**: `Cms.cs`, `Const.cs`, `Enum.cs`. `ICmsProvider` / `CmsEx`를 통해 접근.
2. **의존성 규칙**: View → ViewModel → Model (단방향). 역참조 금지.
3. **비동기**: 표준 `async Task`. 화면 종료 시 취소를 위해 `CancellationToken` 전달.
4. **네트워크**: ViewModel이 `ClientNetwork.Instance` 직접 호출. `INetworkService`/`INavigationService` 생성 금지 (섹션 19 참조).
5. **블록 범위 네임스페이스만 사용**: Unity는 C# 9 타겟 — `namespace X;` 사용 금지.

---

## 16. 네이밍 레퍼런스

| 항목 | 규칙 | 예시 |
|---|---|---|
| ViewModel 클래스 | `{기능}ViewModel` | `InventoryViewModel` |
| View Controller 클래스 | `{기능}View` | `InventoryView` |
| UXML/USS 파일 | `{feature}-view.{uxml,uss}` (kebab) | `inventory-view.uxml` |
| UXML 요소 이름 | BEM `block__element` | `inventory__item-list` |
| USS 클래스 | BEM 및 수식어 | `.inventory__item--selected` |
| UGUI 프리팹 | PascalCase | `DamageText.prefab` |

---

## 17. 신규 UI 기능 체크리스트

- [ ] 프레임워크 결정 (UI Toolkit 기본값; 월드 스페이스용 UGUI)
- [ ] `UI/{Feature}/` 하위에 UXML + 일치하는 USS 생성
- [ ] `ViewModels/{Feature}/` 하위에 ViewModel 생성 (순수 C#)
- [ ] `Views/{Feature}/` 하위에 View Controller 생성 (MonoBehaviour + UIDocument)
- [ ] VContainer에 ViewModel 등록
- [ ] `Awake()`에서 바인딩, `OnDestroy()`에서 언바인딩
- [ ] CMS 텍스트 사용 시 `OnLocaleChanged()` 재정의
- [ ] UXML 이름 + USS 클래스에 BEM 사용
- [ ] 16:9 + 21:9 테스트
- [ ] 해당되는 경우 500개 이상 항목에서 ListView 가상화 확인

---

## 18. unity-cli를 통한 UI Toolkit 검증

`unity-cli screenshot`은 UI Toolkit을 캡처하지 않습니다 (별도 오버레이). Play 모드에서 `unity-cli exec`를 사용하여 요소의 `resolvedStyle`을 쿼리하세요:

```bash
unity-cli exec --usings "UnityEngine.UIElements" "
var root = GameObject.Find(\"UI\").GetComponent<UIDocument>().rootVisualElement;
var btn = root.Q<Button>(\"main-hud__menu-button\");
return $\"{btn?.resolvedStyle.width}x{btn?.resolvedStyle.height}\";"
```
위치, 크기, 색상, backgroundImage, 투명도, display, visibility를 확인하세요.

---

## 19. 향후 아키텍처 진화

- **서비스 레이어 (`Services/`)**: `INetworkService`, `INavigationService`. ViewModel 단위 테스트에서 네트워크 모킹이 필요하거나 두 번째 트랜스포트가 추가될 때 추가합니다. (`ICmsProvider`는 이미 존재함)
- **Result\<T\> 에러 패턴**: 여러 엔드포인트에 일관된 재시도 로직이 필요할 때 추가합니다. 현재의 `NetworkResponse<T>.IsSuccess`/`ErrorData`는 기존 요구 사항을 포괄합니다.

---

## 20. 공통 UI 컴포넌트 (Common/)

### TopBarView — 재화 표시

좌측 상단 재화(Gold/Gem/Labor)는 전용 GameObject에 배치됩니다 (MainView의 자식이 아님). MainView (sortingOrder 0) 위에 렌더링되도록 `sortingOrder: 1`을 설정합니다.

| 레이어 | 경로 |
|---|---|
| UXML | `UI/Common/top-bar.uxml` |
| USS | `UI/Common/top-bar.uss` |
| ViewModel | `ViewModels/Common/TopBarViewModel.cs` |
| View | `Views/Common/TopBarView.cs` |

외부에서 업데이트:
```csharp
topBarView.ViewModel.Gold.Value = "1,000";
topBarView.ViewModel.GemCount.Value = "50";
topBarView.ViewModel.Labor.Value = "3/10";
```

새 재화 슬롯 추가: `top-bar.uxml`에 다른 `top-bar__res-cell`을 확장하고 `TopBarViewModel`에 일치하는 `ReactiveProperty<string>`을 추가하세요. 재화를 `main-view.uxml` / `MainViewModel` 안에 넣지 **마세요**.

---

## 21. CmsEx 규칙 — 원시 CMS 순회 금지

기본 필드가 아닌 것으로 행을 찾기 위해 `CmsManager.GetAllXxxRows()`를 순회하지 마세요. `CmsEx.cs`에 파생된 `Dictionary`를 추가하여 사용하세요.

```csharp
// ✅ 올바름
if (CmsEx.EnumTextRowByEnum.TryGetValue("EConstructCategory", out var row)) { ... }

// ❌ 금지됨
foreach (var row in CmsManager.GetAllEnumTextRows())
    if (row.Enum == "EConstructCategory") { ... }
```

새 파생 맵 추가 방법:
1. `CmsEx`에 private 백킹 필드 + public 지연(lazy) 속성 추가.
2. private `LoadXxx()`에서 맵을 한 번 빌드.
3. `Clear()`에서 필드 초기화.
4. 호출부에서 속성 사용 — 조회용으로 `GetAllXxxRows()` 절대 사용 금지.
5. 모든 `CmsManager.Clear()` 옆에 `CmsEx.Clear()` 추가.