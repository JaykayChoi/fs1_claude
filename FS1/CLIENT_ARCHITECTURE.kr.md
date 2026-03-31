# FS1 클라이언트 아키텍처

## 1. 프로젝트 개요 및 핵심 기술 스택

* **엔진 및 언어**: Unity 6 (C#)
* **아키텍처 패턴**: MVVM (Model - View - ViewModel)
* **DI 컨테이너**: VContainer (코드젠 기반, 고성능, Unity 6 공식 호환)
* **UI 프레임워크**: Unity UI Toolkit (UXML, USS) + UGUI (월드 스페이스 UI)
* **서버 통신**: HTTP/REST 기반 API 통신
* **비동기 처리**: UniTask (async/await 기반)
* **정적 데이터 (기획 데이터)**: Excel → C# 코드로 자동 생성되는 파이프라인(CMS) 사용 (`FS1.Cms` 네임스페이스)
* **기획/도메인 지식**: NotebookLM을 통해 제공되는 기획서 참조

## 2. 프로젝트 폴더 구조

```
Assets/Scripts/
├── Core/                    # 핵심 인프라
│   ├── DI/                  # VContainer Lifetime Scope, Installer
│   ├── Navigation/          # INavigationService, 화면 전환
│   ├── Base/                # ViewModelBase, ReactiveProperty<T>
│   └── State/               # 글로벌 상태 (SessionState, AppState)
├── Services/                # 서비스 인터페이스 및 구현
│   ├── Network/             # INetworkService, HttpClient 래퍼
│   ├── Cms/                 # ICmsProvider (CmsManager 래퍼)
│   └── Resource/            # 리소스 로딩 추상화
├── Models/                  # Domain Models (CMS + Server 데이터 결합)
├── ViewModels/              # 화면별 ViewModel
├── Views/                   # View Controller (MonoBehaviour)
├── UI/                      # UXML, USS 파일
├── Cms/                     # (기존) 자동생성 - 수정 금지
└── Network/                 # (기존) 자동생성 - 수정 금지
```

## 3. 아키텍처 상세 (MVVM 기반)

시스템은 결합도를 낮추고 테스트 가능성을 높이기 위해 엄격한 MVVM 패턴을 따릅니다.

### A. View (UI Toolkit + UGUI)

* **역할**: 사용자에게 데이터를 시각적으로 표시하고 입력을 받습니다. 비즈니스 로직을 절대 포함하지 않습니다.
* **구성 요소**:
    * `UXML` (레이아웃 구조) 및 `USS` (스타일링) — 메뉴, 인벤토리, 상점 등 Screen UI
    * `UGUI` — 전투 HUD, 데미지 텍스트, 미니맵 등 월드 스페이스 UI
    * `View Controller (MonoBehaviour)`: UXML 요소(VisualElement)를 쿼리하고, ViewModel의 상태 변화 이벤트를 구독하여 화면을 갱신하며, UI 이벤트를 ViewModel의 Command(또는 메서드)로 전달합니다.

### B. ViewModel

* **역할**: View의 상태를 관리하고 Model과 View 사이의 중재자 역할을 합니다.
* **특징**:
    * UI Toolkit에 종속되지 않는 **순수 C# 클래스**로 작성합니다.
    * `ViewModelBase`를 상속하여 생명주기를 관리합니다.
    * View에 표시할 데이터를 `ReactiveProperty<T>` 형태로 제공합니다.
    * View에서 발생한 사용자 액션을 처리하기 위해 Service에 API 호출을 위임합니다.

#### ViewModel 생명주기

```csharp
public abstract class ViewModelBase : IDisposable
{
    // 화면 진입 시 파라미터와 함께 호출
    public virtual Task InitializeAsync(object parameter = null) => Task.CompletedTask;

    // 화면이 보일 때 호출 (탭 전환, 뒤로가기로 복귀 시 포함)
    public virtual void OnAppearing() { }

    // 화면이 사라질 때 호출
    public virtual void OnDisappearing() { }

    // ViewModel 파괴 시 호출 (이벤트 구독 해제)
    public virtual void Dispose() { }
}
```

#### 데이터 바인딩 (ReactiveProperty)

경량 ReactiveProperty를 직접 구현하여 사용합니다. 프로젝트 복잡도가 증가하면 R3으로 마이그레이션할 수 있습니다.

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

* **역할**: 애플리케이션의 핵심 비즈니스 로직, 상태, 데이터 액세스를 담당합니다.
* **구성 요소**:

#### Network Service (HTTP/REST)

서버와의 API 통신을 전담합니다. `Result<T>` 패턴으로 에러 처리를 캡슐화합니다.

```csharp
public interface INetworkService
{
    Task<Result<TResponse>> RequestAsync<TResponse>(object request,
        CancellationToken ct = default);
}
```

#### CMS Provider (정적 데이터)

기존 `CmsManager` static 호출을 DI 가능하도록 래핑합니다. 자동 생성된 파일은 수정하지 않습니다.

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
    // 기존 static 호출을 래핑
}
```

#### Domain Model

서버 API의 동적 데이터(DTO)와 CMS의 정적 데이터를 결합하여 ViewModel이 소비할 수 있는 비즈니스 객체를 제공합니다. 기존 Type-safe ID(`ItemNo`, `FacilityNo` 등)를 그대로 활용합니다.

## 4. 네비게이션 시스템

화면 간 이동, 파라미터 전달, 모달/팝업을 관리합니다.

```csharp
public interface INavigationService
{
    /// 지정한 ViewModel의 화면으로 이동
    Task NavigateToAsync<TViewModel>(object parameter = null)
        where TViewModel : ViewModelBase;

    /// 이전 화면으로 복귀
    Task GoBackAsync();

    /// 팝업/모달 표시
    Task ShowPopupAsync<TViewModel>(object parameter = null)
        where TViewModel : ViewModelBase;

    /// 팝업 닫기
    Task ClosePopupAsync();
}
```

**화면 유형:**
* **Screen**: 전체 화면 전환 (Push/Pop 스택 기반)
* **Popup/Modal**: 현재 화면 위에 오버레이
* **Toast**: 비차단 알림 메시지

## 5. 글로벌 상태 관리

여러 화면에서 공유하는 상태를 DI로 관리합니다.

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

## 6. 에러 핸들링 전략

기존 `EErrorCode` 및 `EErrorHandle`을 활용합니다.

```
서버 응답 에러 → EErrorHandle에 따라 분기:
  ├─ None:  무시 (ViewModel에서 직접 처리)
  ├─ Toast: UI 토스트 메시지 (비차단)
  ├─ Close: 현재 화면 닫기 + 에러 표시
  └─ Main: 메인으로 강제 이동 + 재연결

네트워크 에러 → 별도 처리:
  ├─ Timeout:     재시도 팝업 표시
  ├─ NoNetwork:   오프라인 안내 + 재연결 대기
  └─ InvalidToken: 자동 재로그인 플로우
```

## 7. UI Toolkit + UGUI 혼용 전략

| UI 유형 | 프레임워크 | 예시 |
|---------|-----------|------|
| Screen UI (메뉴, 인벤토리, 상점) | UI Toolkit | 영웅 상세, 인벤토리, 우편함 |
| 팝업/모달 | UI Toolkit | 확인 대화상자, 보상 표시 |
| 월드 스페이스 UI | UGUI | 데미지 텍스트, 체력바, 미니맵 |
| 복잡한 연출 UI | UGUI 또는 커스텀 | 가챠 연출, 카드 뒤집기 |

**UI Toolkit 주의사항:**
* ListView 가상화 성능 테스트 필수 (인벤토리, 상점 등 대량 아이템)
* USS는 CSS 서브셋 — 대각선 배치, 원형 메뉴 등은 커스텀 VisualElement 필요
* CJK 폰트 렌더링 및 다이나믹 SDF 폰트 지원 확인 필요
* BEM 네이밍(kebab-case) 적용 (CSHARP_CONVENTION.md 참조)

## 8. 씬 매니지먼트 전략

| 씬 | 역할 |
|----|------|
| Bootstrap | DI 컨테이너 초기화, CMS 로드, 인증 확인 |
| Login | 인증 화면 (ID/비밀번호, 소셜 로그인 등) |
| Main | 메인 게임플레이 씬. 모든 UI는 게임 월드 위에 오버레이 (Additive 로딩으로 UI 레이어 분리). 별도 로비 화면 없이 게임 월드 자체가 메인 허브. |

## 9. 에이전트 AI를 위한 코딩 규칙

1. **정적 데이터(CMS) 수정 금지**: `Cms.cs`, `Const.cs`, `Enum.cs` 등 자동 생성된 파일은 절대 임의로 수정하거나 재생성하지 않습니다. 데이터 조회가 필요할 때는 `ICmsProvider`를 통해서만 접근합니다.
2. **의존성 분리 (Dependency Rule)**: View → ViewModel → Service/Model (단방향). 역방향 참조 금지. Service 간 직접 의존 금지.
3. **Code Convention**: `FS1/CSHARP_CONVENTION.md` 문서를 참고하여 일관된 코딩 스타일을 유지합니다.
4. **비동기 처리**: Network Service와 ViewModel의 API 호출 메서드는 `async Task` 또는 `UniTask`를 사용합니다. `CancellationToken`을 전달하여 화면 이탈 시 요청을 취소합니다.
5. **네이밍 규칙 확장**:
    * ViewModel: `{Feature}ViewModel` (예: `InventoryViewModel`)
    * View Controller: `{Feature}View` (예: `InventoryView`)
    * Service 인터페이스: `I{Name}Service` (예: `INetworkService`)
    * UXML: `{feature}-view.uxml` (kebab-case)
    * USS: `{feature}-view.uss` (kebab-case)

## 10. 단계별 구현 파이프라인

기능을 구현할 때 한 번에 전체를 작성하지 말고, 다음 순서에 따라 분할하여 구현을 진행합니다.

| Step | 내용 | 상세 |
|------|------|------|
| **0** | **인프라 셋업** | VContainer 설치, ReactiveProperty 구현, ViewModelBase 정의, INavigationService 구현, 프로젝트 폴더 구조 생성 |
| **1** | 데이터 레이어 정의 | API DTO 확인 (기존 자동생성 활용), Domain Model 설계, CMS 데이터 매핑 전략 수립 |
| **2** | Service 레이어 작성 | ICmsProvider 래퍼, INetworkService 인터페이스 및 구현체, 에러 핸들링 (Result<T>) |
| **3** | ViewModel 작성 | Model 연동 로직, 상태 프로퍼티 (ReactiveProperty), View를 위한 이벤트 정의 |
| **4** | View 레이어 작성 | UXML 구조 작성 및 USS 스타일링 |
| **5** | View Controller 작성 및 바인딩 | UXML 로드, VisualElement 쿼리, ViewModel 이벤트 구독 및 연결 |
| **6** | 네비게이션 연결 | 화면 간 이동 연결, 파라미터 전달, 딥링크 진입점 |
| **7** | 통합 테스트 | E2E 플로우 검증, 에러 시나리오 테스트, ViewModel 단위 테스트 |
