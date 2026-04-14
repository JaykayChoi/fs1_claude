# Editor Testing Guide

> For known issues and solutions encountered during client development, see [TROUBLESHOOTING_CLIENT.md](TROUBLESHOOTING_CLIENT.md).

## Prerequisites

- Unity Editor open with FS1 project loaded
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

## Running the Full Play Flow

Always start play from **BootstrapScene** to test the complete flow:

1. Open `BootstrapScene` in the editor
2. Press Play
3. The game automatically transitions: `BootstrapScene → LoginScene → (login) → MainScene`

### Login

On the LoginScene UI, enter any dev account credentials (account is created automatically on first login):

- **Account**: any string (min 2 chars), e.g. `testdev`
- **Password**: any string (min 2 chars), e.g. `testpw`

Or use `unity-cli` to login programmatically — takes the exact same code path as a real button click:

```bash
unity-cli exec "
var v = UnityEngine.Object.FindObjectOfType<FS1.Views.Login.LoginView>();
v.DevLoginForCliTest(\"testdev\", \"testpw\");
return \"ok\";
" --usings "FS1.Views.Login"
```

`DevLoginForCliTest` sets the TextField values (triggering `OnAccountChanged`/`OnPasswordChanged`), then calls `OnSubmitClicked()` — identical to pressing the button. `LoginView` automatically transitions to `MainScene` after `LoginSucceeded` fires.

> **Note:** Do NOT use `ClientNetwork.Instance.ReqDevLogin()` directly — it bypasses `LoginViewModel` and `LoginSucceeded` never fires, so the scene transition does not happen.

## Verifying State After Login

```bash
# Check current scene
unity-cli exec "return UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;"

# Check login state
unity-cli exec "return FS1.Network.Store.AccountStore.Instance.IsLoggedIn.ToString();"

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
