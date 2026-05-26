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

---

## CMS / Asset Deletion

### CS2001 "Source file could not be found" after deleting a .cs file

**Symptom**
Deleting a `.cs` file (and its `.meta`) outside Unity causes a persistent `error CS2001`
even after `AssetDatabase.Refresh()`, Bee cache deletion, and `.csproj` cleanup.

**Root cause**
Unity's AssetDatabase retains a GUID entry for the deleted file. The Bee build pipeline
reads this internal registry (not the `.csproj`) to produce its `.rsp` compiler response
files, so the ghost GUID keeps reappearing in `Library/Bee/artifacts/.../*.rsp` across
refreshes and cache wipes.

**Fix**
1. Recreate a minimal placeholder at the original path (e.g. `// Placeholder for deletion`)
2. `unity-cli editor refresh --compile` — compilation succeeds, Unity re-registers the file
3. Delete through `AssetDatabase.DeleteAsset("Assets/...")` — this purges the GUID cleanly
4. Confirm with `unity-cli console --type error`

```bash
# Step 2
unity-cli editor refresh --compile --ignore-version-mismatch

# Step 3
unity-cli exec "var ok = UnityEditor.AssetDatabase.DeleteAsset(\"Assets/Scripts/Cms/CmsGoodsTable.cs\"); UnityEditor.AssetDatabase.Refresh(); return \"deleted=\" + ok;" --ignore-version-mismatch
```

**Prevention**
Always delete `.cs` assets through Unity (Inspector, or `AssetDatabase.DeleteAsset`) rather
than through the file system or git. This ensures the GUID is removed from the internal
database at the same time.
