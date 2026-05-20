---
paths:
  - "FS1/Assets/Scripts/Game/Bootstrap/**"
  - "FS1/Assets/Scripts/Views/Login/**"
  - "FS1/Assets/Scenes/BootstrapScene.unity"
  - "FS1/Assets/Scenes/LoginScene.unity"
  - "FS1/Assets/Scenes/HomesteadScene.unity"
---

# Editor Testing Guide

> For known issues and solutions encountered during client development, see `.claude/TROUBLESHOOTING_CLIENT.md`.

## Prerequisites

- Unity 6 Editor open with FS1 project loaded
- No compile errors in the Console
- Server running (or start it manually per instructions below)

## Starting the Server

If the server is not running, start it manually:

```bash
cd go/lobbyd
go run . -config config/default.yml
```

Verify it's up:
```bash
curl http://127.0.0.1:9001/health
# Expected: 200 OK
```

## Login via unity-cli

Login programmatically — takes the exact same code path as a real button click:

```bash
unity-cli exec "
var v = UnityEngine.Object.FindObjectOfType<FS1.Views.Login.LoginView>();
v.DevLoginForCliTest(\"testdev\", \"testpw\");
return \"ok\";
" --usings "FS1.Views.Login"
```

`DevLoginForCliTest` sets the TextField values (triggering `OnAccountChanged`/`OnPasswordChanged`), then calls `OnSubmitClicked()` — identical to pressing the button. `LoginView` automatically transitions to `HomesteadScene` after `LoginSucceeded` fires.

> **Note:** Do NOT call `ILobbyClient.ReqDevLogin()` directly — it bypasses `LoginViewModel.LoginSucceeded`, so the scene transition does not happen.

## Smoke Test (Manual)

Run this end-to-end after any significant client-side change to verify the core game loop.

### Step 1 — Bootstrap Scene

1. Open `Assets/Scenes/BootstrapScene.unity`
2. Press **Play**

**Expected Console output (in order):**
```
[Bootstrap] Initializing...
CMS Manager initialized asynchronously via IAssetLoader.
[Bootstrap] CMS initialized (async via IAssetLoader)
[Bootstrap] Network initialized
[Bootstrap] Loading LoginScene
```

**Expected result:** LoginScene loads automatically (player is not logged in).

### Step 2 — Dev Login

1. In the LoginScene UI, enter:
   - **Account:** any string (min 2 chars), e.g. `testdev`
   - **Password:** any string (min 2 chars), e.g. `testpw`
2. Click the **Login** button

Account is created automatically on first login.

**Expected Console output:**
```
[AccountStore] Login saved: AccountId=..., Nickname=...
```

**Expected result:** HomesteadScene loads automatically.

### Step 3 — Character Movement

1. In HomesteadScene (after login completes)
2. Press **WASD** or **Arrow keys**

**Expected result:**
- Player character moves in the pressed direction
- Camera follows the character smoothly

### Pass Criteria

All three steps complete with **no red errors** in the Unity Console window.

| Result | Meaning |
|--------|---------|
| Red error | **FAIL** — investigate before merging |
| Yellow warning | Acceptable (investigate if new) |
| No red errors | **PASS** |

Press **Play** again in the Unity Editor to exit Play Mode.

## Verifying State After Login

```bash
# Check current scene
unity-cli exec "return UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;"

# Check player movement system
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

## Checking Errors

```bash
unity-cli console --type error
unity-cli console --type error,warning --lines 20
```

## Using Unique Account IDs

When a test requires a **fresh account** (e.g., verifying initial item distribution, testing first-login flows), use a unique account ID to avoid DB conflicts:

```csharp
// C# (Unity)
string account = System.Guid.NewGuid().ToString("N").Substring(0, 8);
```

```go
// Go server test
account := random.Alphabet(6)
```

This is not needed for every test — only when the test depends on a clean account state.

## Troubleshooting

- If LoginScene loads but login fails: confirm `lobbyd` is running on `localhost:9001`
- If `[Bootstrap]` messages don't appear: check that `[ProjectLifetimeScope]` GameObject exists in BootstrapScene with the `ProjectLifetimeScope` component attached
- Console is at the bottom of the Unity Editor (Window → General → Console)
