# Troubleshooting & Dev Tips

Reference document for known pitfalls, solutions, and tips encountered during FS1 development.
Not required reading — consult when hitting unexpected issues.

---

## Input System

### Player movement stops working after scene transition

**Symptom**
Character spawns in the scene but WASD input does nothing.
`unity-cli exec` confirms `mapEnabled=False | moveEnabled=False`.

**Root cause**
`InputSystemUIInputModule` initializes during `EventSystem.UpdateModules()` on the first frame
after the scene loads. If it shares the same `InputActionAsset` as `PlayerInput`, it disables
the entire asset during setup — leaving the Player action map disabled.

**Fix**
Split into two separate assets:

| Asset | Used by | Contains |
|-------|---------|---------|
| `InputSystem_Actions.inputactions` | `PlayerInput` | Player map only |
| `UIActions.inputactions` | `InputSystemUIInputModule` | UI map only |

Physical separation means UI initialization never touches the Player asset.

**Checklist when adding new scenes or Prefabs with PlayerInput:**
- `PlayerInput.Actions` → `InputSystem_Actions.inputactions`
- `InputSystemUIInputModule.Actions Asset` → `UIActions.inputactions`
- `PlayerInput.UI Input Module` → **None** (keep null — linking causes PlayerInput to
  overwrite the UI module's asset reference on activation)

---

## Login & Scene Transitions

### Calling `ILobbyClient.ReqDevLogin()` directly does not load HomesteadScene

**Symptom**
Invoking `lobby.ReqDevLogin(...)` from `unity-cli exec` logs "Login success" but the scene never transitions.

**Root cause**
`ReqDevLogin` updates `AccountStore` via the `NetworkEventBus` pipeline but does not invoke `LoginViewModel.LoginSucceeded`. `LoginView` listens to `LoginSucceeded` to trigger `IGameSceneService.LoadHomestead()`.

**Fix**
Use `LoginView.DevLoginForCliTest()` — it sets the TextField values (firing `OnAccountChanged` / `OnPasswordChanged`) and calls `OnSubmitClicked()`, the exact same code path as pressing the button.

```bash
unity-cli exec "
var v = UnityEngine.Object.FindObjectOfType<FS1.Views.Login.LoginView>();
v.DevLoginForCliTest(\"testdev\", \"testpw\");
return \"ok\";
" --usings "FS1.Views.Login"
```

`DevLoginForCliTest` is `#if UNITY_EDITOR` only and lives in `LoginView.cs`.
