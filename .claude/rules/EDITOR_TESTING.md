---
paths:
  - "FS1/Assets/Scripts/Core/BootstrapController.cs"
  - "FS1/Assets/Scripts/Core/DI/**"
  - "FS1/Assets/Scripts/Views/Login/**"
  - "FS1/Assets/Scenes/BootstrapScene.unity"
  - "FS1/Assets/Scenes/LoginScene.unity"
  - "FS1/Assets/Scenes/HomesteadScene.unity"
---

# Editor Testing Guide

> For known issues and solutions encountered during client development, see `.claude/TROUBLESHOOTING_CLIENT.md`.

## ⚠️ Diagnostic Test Runners (`FS1/Test/*`) — RUN ONE AT A TIME

The localbackend diagnostic runners are `[MenuItem("FS1/Test/...")]` methods fired with
`unity-cli menu "FS1/Test/Run <X> Tests"` (see `UNITY_CLI.md` for the firing mechanics). They
are **async fire-and-forget** (`UniTaskVoid ... .Forget()`): the `menu` call returns
immediately while the runner keeps executing in the background. Each DB-backed runner opens the
**encrypted SQLite save** (SQLite3MultipleCiphers), runs migrations, and queries on a **shared
connection pool**.

**HARD RULE: never let two DB-backed runners execute at the same time.** Two runners hitting the
shared encrypted-SQLite pool concurrently corrupt its state and **crash the whole Editor**
(native crash — the process dies, all unsaved Editor state is lost; source `.cs` files on disk
are safe). This is the #1 cause of editor crashes during testing.

Two ways this concurrency happens — both forbidden:
1. **Firing several runners in a batch** (e.g. a loop that fires 5–10 menus). They all run at
   once. Never do this.
2. **Firing the next runner before the previous one finished.** Because runners are
   fire-and-forget, **a poll TIMEOUT does NOT mean the runner stopped** — it is still running.
   Proceeding to the next runner on timeout overlaps two runs → crash. **Never auto-proceed on
   timeout.**

### Safe sequential procedure (mandatory)

1. **One runner per step.** Clear console, fire exactly one `menu`.
2. **Wait for THAT runner's completion line** before firing anything else: each runner logs
   `=== <RunnerName> 테스트 완료: N passed, M failed ===` (and most also stash the result in
   PlayerPrefs/EditorPrefs). Poll `unity-cli console --type log,error` for that specific line.
3. **Use a generous ceiling (≥180 s).** After a `refresh --compile` / domain reload the Editor
   is busy and the first runner starts late — wait for idle (`status` = ready AND a no-op `exec`
   succeeds) before firing, or the runner outlives a short poll window.
4. **If the completion line never appears, STOP — do not fire the next runner.** Investigate
   (read the console); the prior runner may still be mid-flight.

### Stale-DB recovery (after a crash or an overlapped run)

A half-migrated leftover DB makes the next run fail with `table ... already exists` /
`no such table` / `Could not open database file (CannotOpen)`. These are **isolation artifacts,
not test regressions**. Recover:

1. Force a domain reload to release any orphaned SQLite handle:
   `echo 'UnityEditor.EditorUtility.RequestScriptReload(); return "ok";' | unity-cli exec --ignore-version-mismatch`
2. Wait ~8 s, then delete the runner's save DB:
   `%USERPROFILE%\AppData\LocalLow\DefaultCompany\FS1\LocalBackend_<steamId>.db` (and its `.bak`).
3. Re-run the single runner. A clean run reproduces the expected pass count.

`RunBootDiSmoke` needs the live container — enter Play mode first (`editor play --wait`), confirm
`status` = playing, fire it, then `editor stop`. It is NOT a DB-pool runner but still follow the
one-at-a-time discipline.

## Choosing a Test Path

Two lanes reach gameplay in the editor. Pick the lane **before** testing:

| Test target | Lane |
|---|---|
| Anything that does NOT verify lobbyd/server behavior itself — in-game object behavior (spawn, placement, movement), rendering, Y-sort, animation, click/hit-testing, UI, scene logic, input, and data-dependent flows that merely consume backend state (facility, inventory, mail, fleet) | **Steam (localbackend) lane — default** |
| Server behavior itself: lobbyd request/response, server-side validation, session handling, server DB state | Server lane |
| Steam-excluded features — gatewayd, pushd, chat (`STEAM_BUILD_MODE.md`) | Server lane (only option) |

**Default to the Steam lane.** It needs no lobbyd process and no dev account state. The criterion is "does this test verify the server?", not "does this test touch data" — in Steam mode the same client code (Stores, ViewModels, gameplay) runs unchanged, with `LocalXBackend` (localbackend SQLite) standing in for the server (`LOCALBACKEND.md`). A facility-placement or inventory test is a Steam-lane test.

## Steam (localbackend) Lane — Default

### Prerequisites

- Unity 6 Editor open with FS1 project loaded
- No compile errors in the Console
- No server needed

### Entering gameplay (Continue — default)

1. Open `Assets/Scenes/BootstrapScene.unity`, then:

```bash
unity-cli console --clear --ignore-version-mismatch
unity-cli editor play --ignore-version-mismatch
```

2. Wait for LoginScene (Bootstrap transitions automatically; re-run this command until it returns `LoginScene`):

```bash
unity-cli exec 'return UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;' --ignore-version-mismatch
```

3. Fire Continue — loads the most recent save, no save accumulation:

```bash
unity-cli exec 'var v = UnityEngine.Object.FindObjectOfType<FS1.Views.Login.LoginView>(); if (v == null) return "LoginView not found"; Cysharp.Threading.Tasks.UniTaskExtensions.Forget(v.SteamContinueForCliTest()); return "fired";' --ignore-version-mismatch
```

   The helper returns a `UniTask` and `exec` cannot `await`, so fire it with `UniTaskExtensions.Forget` and confirm by polling (next step).

4. Confirm arrival (HomesteadScene loads within a few seconds — re-run the scene check until it returns `HomesteadScene`) and check for errors:

```bash
unity-cli exec 'return UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;' --ignore-version-mismatch
# Expected: HomesteadScene
unity-cli console --type error --ignore-version-mismatch
# Expected: []
```

When done, exit Play mode: `unity-cli editor stop --ignore-version-mismatch`.

### New Game — when fresh seeded state is needed

Use `SteamNewGameForCliTest()` instead of `SteamContinueForCliTest()` in step 3 (same command shape) when the test depends on initial seeded state — default items / facilities / fleets / mail, the localbackend mirror of first-login distribution. This is the Steam-lane counterpart of the server lane's "Using Unique Account IDs" section.

Do NOT default to New Game: every call creates a permanent save in the local encrypted DB, and Continue afterwards loads that newest save. Delete leftover test saves from the Steam login save list when done.

`SteamLoadGameForCliTest(SaveId)` also exists for loading one specific save — see `LoginView.Steam.cs`.

All three helpers live in `LoginView.Steam.cs` (`#if UNITY_EDITOR`), apply `BuildMode.Steam`, and run the exact same flow as clicking the Steam login menu buttons.

### Localbackend coverage

Item / Crew / Facility / Fleet / Mail (+ the dev Cheat backend) all work in localbackend mode — details in `LOCALBACKEND.md`. Features absent from the Steam build are listed in `STEAM_BUILD_MODE.md`.

## Server Lane

For tests that verify lobbyd behavior itself, or touch Steam-excluded features.

### Prerequisites

- Unity 6 Editor open with FS1 project loaded
- No compile errors in the Console
- Server running (or start it manually per instructions below)

### Starting the server

```bash
cd go/lobbyd
go run . -config config/default.yml
```

Verify it's up:
```bash
curl http://127.0.0.1:9001/health
# Expected: 200 OK
```

### Login via unity-cli

Login programmatically — takes the exact same code path as a real button click:

```bash
unity-cli exec 'var v = UnityEngine.Object.FindObjectOfType<FS1.Views.Login.LoginView>(); v.DevLoginForCliTest("testdev", "testpw"); return "ok";' --ignore-version-mismatch
```

`DevLoginForCliTest` sets the TextField values (triggering `OnAccountChanged`/`OnPasswordChanged`), then calls `OnSubmitClicked()` — identical to pressing the button. `LoginView` automatically transitions to `HomesteadScene` after `LoginSucceeded` fires.

> **Note:** Do NOT call `ILobbyClient.ReqDevLogin()` directly — it bypasses `LoginViewModel.LoginSucceeded`, so the scene transition does not happen.

### Smoke Test (Manual)

Run this end-to-end after any significant change to the login/server path to verify the core game loop.

#### Step 1 — Bootstrap Scene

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

#### Step 2 — Dev Login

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

#### Step 3 — Character Movement

1. In HomesteadScene (after login completes)
2. Press **WASD** or **Arrow keys**

**Expected result:**
- Player character moves in the pressed direction
- Camera follows the character smoothly

#### Pass Criteria

All three steps complete with **no red errors** in the Unity Console window.

| Result | Meaning |
|--------|---------|
| Red error | **FAIL** — investigate before merging |
| Yellow warning | Acceptable (investigate if new) |
| No red errors | **PASS** |

Press **Play** again in the Unity Editor to exit Play Mode.

### Using Unique Account IDs

When a server-lane test requires a **fresh account** (e.g., verifying initial item distribution, testing first-login flows), use a unique account ID to avoid DB conflicts:

```csharp
// C# (Unity)
string account = System.Guid.NewGuid().ToString("N").Substring(0, 8);
```

```go
// Go server test
account := random.Alphabet(6)
```

This is not needed for every test — only when the test depends on a clean account state. (Steam-lane equivalent: New Game.)

## Verifying State After Login

Works in both lanes once HomesteadScene is loaded:

```bash
# Check current scene
unity-cli exec 'return UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;' --ignore-version-mismatch

# Check player movement system
unity-cli exec 'var pi = UnityEngine.Object.FindObjectOfType<UnityEngine.InputSystem.PlayerInput>(); if (pi == null) return "PlayerInput not found"; var move = pi.actions.FindAction("Move"); var map = pi.actions.FindActionMap("Player"); return string.Format("mapEnabled={0} | moveEnabled={1} | inputIsActive={2}", map != null ? map.enabled.ToString() : "null", move != null ? move.enabled.ToString() : "null", pi.inputIsActive);' --ignore-version-mismatch
```

## Checking Errors

```bash
unity-cli console --type error --ignore-version-mismatch
unity-cli console --type error,warning --lines 20 --ignore-version-mismatch
```

## Troubleshooting

- Steam lane: Continue requires at least one existing save — on a fresh machine run New Game first
- Server lane: if LoginScene loads but login fails, confirm `lobbyd` is running on `localhost:9001`
- If `[Bootstrap]` messages don't appear: check that `[ProjectLifetimeScope]` GameObject exists in BootstrapScene with the `ProjectLifetimeScope` component attached
- Console is at the bottom of the Unity Editor (Window → General → Console)
