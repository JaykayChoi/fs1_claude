<!-- 이 파일은 TROUBLESHOOTING_CLIENT.md 의 한글 번역본입니다. Claude는 이 파일을 읽지 않습니다. -->

# 트러블슈팅 & 개발 팁

FS1 개발 중 발견한 함정, 해결책, 팁을 기록한 레퍼런스 문서.
필수 문서가 아닌 참고용 — 예상치 못한 문제 발생 시 참고.

---

## Input System

### 씬 전환 후 플레이어 이동이 안 됨

**증상**
캐릭터가 MainScene에 스폰되지만 WASD 입력이 동작하지 않음.
`unity-cli exec`으로 확인하면 `mapEnabled=False | moveEnabled=False`.

**근본 원인**
`InputSystemUIInputModule`이 씬 로드 후 첫 프레임의 `EventSystem.UpdateModules()` 초기화 시
동작함. `PlayerInput`과 동일한 `InputActionAsset`을 공유하면 초기화 중 asset 전체를
비활성화하여 Player action map이 꺼진 상태로 남음.

**적용된 수정 (영구 해결)**
두 개의 별도 asset으로 분리:

| Asset | 사용처 | 포함 내용 |
|-------|--------|-----------|
| `InputSystem_Actions.inputactions` | `PlayerInput` | Player map만 |
| `UIActions.inputactions` | `InputSystemUIInputModule` | UI map만 |

물리적 분리로 UI 초기화가 Player asset에 전혀 영향을 줄 수 없게 됨.

**새 씬 또는 PlayerInput이 있는 Prefab 추가 시 체크리스트:**
- `PlayerInput.Actions` → `InputSystem_Actions.inputactions`
- `InputSystemUIInputModule.Actions Asset` → `UIActions.inputactions`
- `PlayerInput.UI Input Module` → **None** (null 유지 — 연결 시 PlayerInput이 활성화될 때
  UI 모듈의 asset 참조를 덮어씌움)

---

## Unity Editor / unity-cli

### `ClientNetwork.ReqDevLogin()` 호출 후 MainScene으로 전환되지 않음

**증상**
`unity-cli exec`에서 `ClientNetwork.Instance.ReqDevLogin()`을 호출하면
"Login success"가 로그에 찍히지만 씬 전환이 일어나지 않음.

**근본 원인**
`ReqDevLogin`은 `AccountStore`를 업데이트하지만 `LoginViewModel.LoginSucceeded`를 호출하지
않음. `LoginView`는 `LoginSucceeded`를 듣고 `SceneManager.LoadScene("MainScene")`을 실행함.

**해결책**
대신 `LoginView.DevLoginForCliTest()`를 사용 — TextField 값을 설정하고 `OnSubmitClicked()`를
호출하므로 실제 버튼 클릭과 완전히 동일한 코드 경로를 탐:

```bash
unity-cli exec "
var v = UnityEngine.Object.FindObjectOfType<FS1.Views.Login.LoginView>();
v.DevLoginForCliTest(\"testdev\", \"testpw\");
return \"ok\";
" --usings "FS1.Views.Login"
```

`DevLoginForCliTest`는 `#if UNITY_EDITOR` 전용이며 `LoginView.cs`에 정의되어 있음.
