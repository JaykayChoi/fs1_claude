# FS1 클라이언트 아키텍처

> 이 파일은 `CLIENT_ARCHITECTURE.md` 의 네비게이션 섹션에 대한 한국어 참고 번역입니다.
> Claude 는 이 파일을 읽지 않습니다 (사용자 참고용).

## 1. 프로젝트 개요 및 핵심 기술 스택

* **엔진 및 언어**: Unity 6 (C#)
* **아키텍처 패턴**: MVVM (Model - View - ViewModel)
* **DI 컨테이너**: VContainer (코드 생성 기반, 고성능, Unity 6 공식 호환)
* **UI 프레임워크**: Unity UI Toolkit (UXML, USS) + UGUI (월드 스페이스 UI)
* **서버 통신**: HTTP/REST 기반 API 통신
* **비동기 처리**: UniTask (async/await 기반)
* **정적 데이터 (기획 데이터)**: 엑셀에서 C# 코드로 자동 생성되는 파이프라인(CMS) (`FS1.Cms` 네임스페이스)
* **기획/도메인 지식**: NotebookLM을 통해 제공되는 참고 기획 문서

## 2. 프로젝트 폴더 구조

```
Assets/Scripts/
├── Core/                    # 핵심 인프라
│   ├── DI/                  # VContainer LifetimeScope (ProjectLifetimeScope)
│   ├── Base/                # ViewModelBase, ReactiveProperty<T>
│   └── Utility/             # 헬퍼 클래스 (PlaceholderSprites 등)
├── Models/                  # Store (AccountStore 등) — DI를 통한 서버 데이터 영속성 유지
├── ViewModels/              # 화면별 ViewModel
├── Views/                   # View Controller (MonoBehaviour)
├── UI/                      # UXML, USS 파일
├── Game/                    # 게임플레이 시스템 (World, Player, Camera, Debug)
├── Cms/                     # 기획 데이터 (엑셀 → 자동 생성 테이블 + 수동 CmsProvider)
├── Network/                 # 서버 통신 (ClientNetwork, HTTP 트랜스포트, 프로토콜 DTO)
├── Test/                    # 통합 및 단위 테스트
└── Editor/                  # 에디터 전용 툴 및 임포터
```

## 3. 아키텍처 상세 (MVVM 기반)

결합도를 낮추고 테스트 용이성을 높이기 위해 엄격한 MVVM 패턴을 따릅니다.

### A. View (UI Toolkit + UGUI)

* **역할**: 사용자에게 데이터를 시각적으로 표시하고 입력을 받습니다. 비즈니스 로직을 절대 포함하지 않습니다.
* **구성 요소**:
    * `UXML` (레이아웃 구조) 및 `USS` (스타일링) — 메뉴, 인벤토리, 상점 등의 화면 UI
    * `UGUI` — 데미지 텍스트, 체력 바, 미니맵 등의 월드 스페이스 UI
    * `View Controller (MonoBehaviour)`: UXML 요소(VisualElement)를 쿼리하고, ViewModel의 상태 변경 이벤트를 구독하여 화면을 업데이트하며, UI 이벤트를 ViewModel의 Command(또는 메서드)로 전달합니다.
    * 인게임 전체 화면 HUD 뷰의 경우, `SceneManager`를 사용하는 대신 `HudManager`(스택 + 숏컷 상태 캐싱)에 연결되도록 `HudViewBase`(섹션 4 참조)를 확장합니다.

### B. ViewModel

* **역할**: View의 상태를 관리하며 Model과 View 사이의 중재자 역할을 합니다.
* **특징**:
    * UI Toolkit 종속성 없이 **순수 C# 클래스**로 작성됩니다.
    * 수명 주기 관리를 위해 `ViewModelBase`를 상속합니다.
    * `ReactiveProperty<T>`를 통해 View 표시에 필요한 데이터를 제공합니다.
    * View에서 발생한 사용자 작업 처리를 위해 API 호출을 Service에 위임합니다.

#### ViewModel 수명 주기

```csharp
public abstract class ViewModelBase : IDisposable
{
    // 매개변수와 함께 화면 진입 시 호출됨
    public virtual Task InitializeAsync(object parameter = null) => Task.CompletedTask;

    // 화면이 표시될 때 호출됨 (탭 전환, 뒤로 가기 포함)
    public virtual void OnAppearing() { }

    // 화면이 숨겨질 때 호출됨
    public virtual void OnDisappearing() { }

    // ViewModel 파괴 시 호출됨 (이벤트 구독 해제)
    public virtual void Dispose() { }
}
```

#### 데이터 바인딩 (ReactiveProperty)

가벼운 ReactiveProperty가 직접 구현되어 있습니다. 프로젝트 복잡도가 증가하면 R3로 마이그레이션할 수 있습니다.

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

### C. Model & Service

* **역할**: 핵심 비즈니스 로직, 상태 및 데이터 액세스를 처리합니다.

#### 네트워크 (ClientNetwork)

`ClientNetwork`는 VContainer에 등록된 MonoBehaviour 싱글톤입니다. HTTP POST + JSON을 통한 모든 서버 통신, 세션 관리, 이벤트 발행을 처리합니다.

```csharp
// ViewModel은 ClientNetwork를 직접 호출함 (VContainer를 통해 주입됨)
var result = await clientNetwork.ReqDevLogin(account, password);
if (result.IsSuccess) { /* result.Data */ }
```

응답은 Store 구독을 위해 `NetworkEventBus`를 통해 발행됩니다. 전체 요청/응답 패턴은 `Network/NETWORK_API_GUIDE.md`를 참조하세요.

#### CMS Provider (정적 데이터)

`CmsProvider`는 `CmsManager`의 정적 호출을 래핑합니다. 자동 생성된 테이블 파일은 수정하지 않습니다.

```csharp
public class CmsProvider : ICmsProvider
{
    public CmsItemRow GetItem(ItemNo no) => CmsManager.GetItem(no);
}
```

#### 도메인 모델

서버 API의 동적 데이터(`*_gen.cs`의 DTO)와 CMS 정적 데이터를 결합합니다. 기존의 타입 안전(Type-safe) ID(`ItemNo`, `FacilityNo` 등)를 그대로 활용합니다.

## 4. UI 인터페이스

### 씬(Scene) 레벨 네비게이션
현재 씬 전환을 위해 `SceneManager.LoadScene()` 직접 호출을 사용합니다.
씬 흐름: Bootstrap → Login → Main.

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
- `OnEnterHud(object shortcut)` — 숏컷에서 상태 복원 (null = 최초 진입)
- `OnLeaveHud()` — 상태 보존을 위한 숏컷 반환
- `OnBackRequested()` — 뒤로 가기 이벤트를 내부적으로 소비하려면 true 반환 (예: 하위 패널 닫기)

### 팝업 시스템 (PopupManager)

스택 기반 뒤로 가기 시스템을 통해 오버레이 팝업을 관리합니다.

```csharp
// Core/Popup/PopupManager.cs
public sealed class PopupManager : MonoBehaviour
{
    public void RegisterPopup(PopupViewBase popup);
    public void UnregisterPopup(PopupViewBase popup);
    public bool HandleBackButton();     // 최상단 팝업 닫기
    public void ForceCloseAll();        // 모든 팝업 닫기 (세션 만료 등)
    public bool HasOpenPopups { get; }
}
```

모든 팝업 뷰는 `PopupViewBase`를 확장합니다:
- UXML: 루트의 첫 번째 자식은 `<block>__backdrop` (클릭 → 닫기), 백드롭의 첫 번째 자식은 `<block>__panel` (이벤트 전파 중단, StopPropagation)
- `OpenPopup()` — 표시 및 등록
- `RequestClose()` — 닫기 및 등록 해제
- `OpenPopupAsync()` — 확인 다이얼로그를 위해 `Task<bool>` 반환
- `SetResult(bool)` — 팝업 내부에서 Task 결과 처리(resolve)

### 뒤로 가기 버튼 우선순위 (MainView.Update 내부)
```
1. PopupManager.HandleBackButton()      → 최상단 팝업 닫기
2. HudManager.HandleBackButton() → OnBackRequested() 호출 후 GoBack()
3. viewModel.ToggleMenu()               → 기본 동작
```

## 5. 전역 상태 관리

VContainer DI를 통해 여러 화면 간의 공유 상태를 관리합니다. Store는 MonoBehaviour가 아닌 싱글톤으로 등록된 순수 C# 클래스입니다.

```csharp
// Models/AccountStore.cs — 로그인 데이터를 보관하며 VContainer를 통해 주입됨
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

`ProjectLifetimeScope`에 등록:
```csharp
builder.Register<AccountStore>(Lifetime.Singleton);
```

## 6. 에러 처리 전략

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

## 7. UI Toolkit + UGUI 혼합 전략

| UI 유형 | 프레임워크 | 예시 |
|---------|-----------|---------|
| 화면 UI (메뉴, 인벤토리, 상점) | UI Toolkit | 영웅 상세, 인벤토리, 우편함 |
| 팝업/모달 | UI Toolkit | 확인 다이얼로그, 보상 표시 |
| 월드 스페이스 UI | UGUI | 데미지 텍스트, 체력 바, 미니맵 |
| 복잡한 애니메이션 UI | UGUI 또는 커스텀 | 가챠 애니메이션, 카드 뒤집기 |

**UI Toolkit 참고 사항:**
* ListView 가상화 성능 테스트 필요 (항목이 많은 인벤토리, 상점 등)
* USS는 CSS의 서브셋입니다 — 대각선 레이아웃, 원형 메뉴 등은 커스텀 VisualElement가 필요합니다.
* CJK 폰트 렌더링 및 동적 SDF 폰트 지원 검증이 필요합니다.

## 8. 씬 관리 전략

| 씬 (Scene) | 역할 |
|-------|------|
| Bootstrap | DI 컨테이너 초기화, CMS 로드, 인증 확인 |
| Login | 인증 화면 (ID/비밀번호, 소셜 로그인 등) |
| Main | 메인 게임플레이 씬. 모든 UI는 게임 월드 위에 오버레이됩니다 (UI 레이어 분리를 위해 Additive 로딩 방식 사용). 별도의 로비 화면은 존재하지 않으며, 게임 월드 자체가 메인 허브입니다. |

## 9. AI 에이전트를 위한 코딩 규칙

1. **정적 데이터(CMS) 수정 금지**: `Cms.cs`, `Const.cs`, `Enum.cs`와 같이 자동 생성된 파일을 절대 임의로 수정하거나 재생성하지 마세요. 데이터는 오직 `ICmsProvider`를 통해서만 액세스합니다.
2. **의존성 분리 (의존성 규칙)**: View → ViewModel → Service/Model (단방향). 역참조는 불가능합니다. Service 간 직접적인 의존성도 피합니다.
3. **비동기 처리**: Network Service 및 ViewModel의 API 호출 메서드는 `async Task` 또는 `UniTask`를 사용합니다. 화면 종료 시 요청을 취소할 수 있도록 `CancellationToken`을 전달합니다.
4. **확장 네이밍 규칙**:
    * ViewModel: `{기능}ViewModel` (예: `InventoryViewModel`)
    * View Controller: `{기능}View` (예: `InventoryView`)
    * Service 인터페이스: `I{이름}Service` (예: `INetworkService`)
    * UXML: `{feature}-view.uxml` (kebab-case 형식)
    * USS: `{feature}-view.uss` (kebab-case 형식)

## 10. 단계별 구현 파이프라인

| 단계 | 내용 | 세부 정보 |
|------|---------|---------|
| **0** | **인프라 설정** | VContainer 설치, ReactiveProperty, ViewModelBase, ProjectLifetimeScope, 폴더 구조 |
| **1** | 데이터 레이어 정의 | API DTO 확인(기존 자동 생성된 것 사용), Models/에 Store 추가, LifetimeScope에 등록 |
| **2** | ViewModel 구현 | 생성자를 통한 Store/ClientNetwork 주입, 상태 속성(ReactiveProperty), View를 위한 이벤트 정의 |
| **3** | View 레이어 구현 | UXML 구조 생성 및 USS 스타일링 |
| **4** | View Controller 구현 및 바인딩 | UXML 로딩, VisualElement 쿼리, ViewModel 이벤트 구독 및 연결 |
| **5** | 네비게이션 연결 | SceneManager를 통한 씬 간 이동; `HudManager`(`Core/Navigation/`) + `HudViewBase`(숏컷 상태 캐싱, 백 스택)를 통한 인게임 HUD 네비게이션; `PopupManager`(`Core/Popup/`) + `PopupViewBase`를 통한 팝업 |
| **6** | 통합 테스트 | E2E 흐름 검증, 에러 시나리오 테스트, 에디터 스모크 테스트 |

## 11. 향후 아키텍처 발전 방향

### Service 레이어 (`Services/`)

**도입 시기:** ViewModel 단위 테스트에서 네트워크 호출을 모킹(mock)해야 하거나, 두 번째 트랜스포트 계층이 추가될 때.

**내용:** `Services/Network/INetworkService`, `Services/Cms/ICmsProvider`, `Services/Resource/`

**현재 도입하지 않은 이유:** 아직 ViewModel이 2개뿐이며, ClientNetwork는 이미 VContainer를 통해 주입 가능하기 때문입니다.

### Result\<T\> 에러 패턴

**도입 시기:** 여러 API 엔드포인트에서 재시도 로직을 포함한 일관된 에러 처리가 필요해질 때.

**현재 도입하지 않은 이유:** 현재의 `IsSuccess`/`ErrorData`를 포함하는 `NetworkResponse<T>` 구조로 기존 요구사항을 충분히 커버할 수 있기 때문입니다.

## 12. 뷰 모드 정책

클라이언트는 두 가지 뷰 모드(`GameConfig.ViewMode`)를 지원합니다: `TopDown`(탑다운) 및 `QuarterView`(쿼터뷰).

- **TopDown**: 현재 작동 상태를 유지합니다. 퇴행(Regression)이 발생해서는 안 됩니다.
- **QuarterView** (아이소메트릭 다이아몬드 그리드, 2:1 비율): **앞으로 진행되는 모든 신규 개발은 이 모드를 기본 뷰로 타겟팅합니다**.

### 규칙

- 새로운 스포너/배치/충돌 시스템을 추가할 때는 `Grid.CellToWorld()`를 사용하세요. — 맵 좌표 변환 수학을 절대 하드코딩하지 마십시오.
- 방향에 의존하는 입력 처리를 추가할 때는 화면의 45° 대각선이 아닌 아이소메트릭 그리드 축에 맞추십시오 (`PlayerController.ApplyViewRemapping` 참고).
- 시설 및 캐릭터의 스프라이트/아트는 아이소메트릭(쿼터뷰) 구도를 타겟으로 제작되어야 합니다.
- `TopDown` 지원은 유지 보수 목적으로만 수행됩니다 — 문제가 발생하면 수정하되, TopDown 전용의 신규 기능은 추가하지 마십시오.