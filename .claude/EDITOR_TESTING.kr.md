<!-- 이 파일은 EDITOR_TESTING.md 의 한글 번역본입니다. Claude는 이 파일을 읽지 않습니다. -->

# 에디터 테스트 가이드

> 클라이언트 개발 중 발생한 알려진 이슈와 해결책은 [TROUBLESHOOTING_CLIENT.md](TROUBLESHOOTING_CLIENT.md)를 참고하세요.

## 사전 조건

- Unity 6 Editor가 열려있고 FS1 프로젝트가 로드된 상태
- Console에 컴파일 에러 없음
- 서버가 실행 중 (아래 지침에 따라 직접 시작 가능)

## 서버 시작하기

서버가 실행 중이 아닐 경우, 직접 시작합니다:

```bash
cd go/lobbyd
go run . -config config/default.yml
```

정상 실행 확인:
```bash
curl http://127.0.0.1:9001/health
# 기대값: 200 OK
```

## unity-cli를 사용한 로그인

프로그래밍 방식으로 로그인 — 실제 버튼 클릭과 완전히 동일한 코드 경로:

```bash
unity-cli exec "
var v = UnityEngine.Object.FindObjectOfType<FS1.Views.Login.LoginView>();
v.DevLoginForCliTest(\"testdev\", \"testpw\");
return \"ok\";
" --usings "FS1.Views.Login"
```

`DevLoginForCliTest`는 TextField 값을 설정(`OnAccountChanged`/`OnPasswordChanged` 콜백 트리거)한 뒤 `OnSubmitClicked()`를 호출합니다 — 버튼 클릭과 동일합니다. `LoginSucceeded` 이벤트 발생 후 `LoginView`가 자동으로 `MainScene`으로 씬 전환합니다.

> **주의:** `ClientNetwork.Instance.ReqDevLogin()`을 직접 호출하지 마세요 — `LoginViewModel`을 우회하므로 `LoginSucceeded`가 발생하지 않아 씬 전환이 이루어지지 않습니다.

## 스모크 테스트 (수동)

클라이언트 주요 변경 후 핵심 게임 루프를 검증하기 위해 전체를 실행합니다.

### Step 1 — Bootstrap Scene

1. `Assets/Scenes/BootstrapScene.unity` 열기
2. **Play** 버튼 클릭

**Console 예상 출력 (순서대로):**
```
[Bootstrap] Initializing...
[Bootstrap] CMS initialized
[Bootstrap] Network initialized
[Bootstrap] Loading LoginScene
```

**예상 결과:** LoginScene이 자동으로 로드됨 (로그인 상태 아님)

### Step 2 — 개발용 로그인

1. LoginScene UI에서 입력:
   - **Account:** 2자 이상 아무 문자열, 예: `testdev`
   - **Password:** 2자 이상 아무 문자열, 예: `testpw`
2. **Login** 버튼 클릭

최초 로그인 시 계정이 자동 생성됩니다.

**Console 예상 출력:**
```
[AccountStore] Login saved: AccountId=..., Nickname=...
```

**예상 결과:** MainScene이 자동으로 로드됨

### Step 3 — 캐릭터 이동

1. 로그인 완료 후 MainScene에서
2. **WASD** 또는 **방향키** 입력

**예상 결과:**
- 플레이어 캐릭터가 누른 방향으로 이동
- 카메라가 캐릭터를 부드럽게 따라감

### 통과 기준

세 단계 모두 Unity Console에 **빨간 에러 없이** 완료되어야 합니다.

| 결과 | 의미 |
|------|------|
| 빨간 에러 | **실패** — 머지 전 원인 파악 필요 |
| 노란 경고 | 허용 (새로 생긴 경고라면 확인 권장) |
| 빨간 에러 없음 | **통과** |

Unity Editor에서 **Play** 버튼을 다시 클릭하면 Play Mode 종료.

## 로그인 후 상태 검증

```bash
# 현재 씬 확인
unity-cli exec "return UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;"

# 플레이어 이동 시스템 확인
unity-cli exec "
var pi = UnityEngine.Object.FindObjectOfType<UnityEngine.InputSystem.PlayerInput>();
if (pi == null) return \"PlayerInput not found\";
var move = pi.actions.FindAction(\"Move\");
var map = pi.actions.FindActionMap(\"Player\");
return string.Format(\"mapEnabled={0} | moveEnabled={1} | inputIsActive={2}\",
    map != null ? map.enabled.ToString() : \"null\",
    move != null ? move.enabled.ToString() : \"null\",
    pi.inputIsActive);
" --usings "UnityEngine.InputSystem"
```

## 에러 확인

```bash
unity-cli console --type error
unity-cli console --type error,warning --lines 20
```

## 고유 계정 ID 사용

테스트에서 **신규 계정**이 필요한 경우 (예: 초기 아이템 지급 확인, 최초 로그인 흐름 테스트), 고유 계정 ID를 사용하여 DB 충돌을 방지합니다:

```csharp
// C# (Unity)
string account = System.Guid.NewGuid().ToString("N").Substring(0, 8);
```

```go
// Go 서버 테스트
account := random.Alphabet(6)
```

모든 테스트에 필요한 것은 아닙니다 — 깨끗한 계정 상태에 의존하는 테스트에서만 사용합니다.

## 문제 해결

- LoginScene 로드됐지만 로그인 실패: `lobbyd`가 `localhost:9001`에서 실행 중인지 확인
- `[Bootstrap]` 메시지가 안 나타남: BootstrapScene에 `[ProjectLifetimeScope]` GameObject가 있고 `ProjectLifetimeScope` 컴포넌트가 붙어있는지 확인
- Console 위치: Unity Editor 하단 (Window → General → Console)
