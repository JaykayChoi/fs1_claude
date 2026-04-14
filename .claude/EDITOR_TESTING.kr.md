<!-- 이 파일은 EDITOR_TESTING.md 의 한글 번역본입니다. Claude는 이 파일을 읽지 않습니다. -->

# 에디터 테스트 가이드

> 클라이언트 개발 중 발생한 알려진 이슈와 해결책은 [TROUBLESHOOTING_CLIENT.md](TROUBLESHOOTING_CLIENT.md)를 참고하세요.

## 사전 조건

- Unity Editor가 열려있고 FS1 프로젝트가 로드된 상태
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

## 전체 플레이 플로우 실행

전체 플로우 테스트 시 반드시 **BootstrapScene** 에서 플레이를 시작합니다:

1. 에디터에서 `BootstrapScene` 열기
2. Play 버튼 누르기
3. 자동으로 전환: `BootstrapScene → LoginScene → (로그인) → MainScene`

### 로그인

LoginScene UI에서 임의의 개발 계정 정보를 입력합니다 (최초 로그인 시 계정이 자동 생성됩니다):

- **Account**: 2자 이상 아무 문자열, 예: `testdev`
- **Password**: 2자 이상 아무 문자열, 예: `testpw`

또는 `unity-cli`를 사용해 프로그래밍 방식으로 로그인 — 실제 버튼 클릭과 완전히 동일한 코드 경로를 탑니다:

```bash
unity-cli exec "
var v = UnityEngine.Object.FindObjectOfType<FS1.Views.Login.LoginView>();
v.DevLoginForCliTest(\"testdev\", \"testpw\");
return \"ok\";
" --usings "FS1.Views.Login"
```

`DevLoginForCliTest`는 TextField 값을 설정(`OnAccountChanged`/`OnPasswordChanged` 콜백 트리거)한 뒤 `OnSubmitClicked()`를 호출합니다 — 버튼 클릭과 동일합니다. `LoginSucceeded` 이벤트 발생 후 `LoginView`가 자동으로 `MainScene`으로 씬 전환합니다.

> **주의:** `ClientNetwork.Instance.ReqDevLogin()`을 직접 호출하지 마세요 — `LoginViewModel`을 우회하므로 `LoginSucceeded`가 발생하지 않아 씬 전환이 이루어지지 않습니다.

## 로그인 후 상태 검증

```bash
# 현재 씬 확인
unity-cli exec "return UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;"

# 로그인 상태 확인
unity-cli exec "return FS1.Network.Store.AccountStore.Instance.IsLoggedIn.ToString();"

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
