---
paths:
  - "FS1/**/*.cs"
  - "FS1/**/*.unity"
  - "FS1/**/*.prefab"
  - "FS1/**/*.asset"
  - "FS1/**/*.uxml"
  - "FS1/**/*.uss"
---

# Unity CLI Usage

`unity-cli` is installed and configured. Use it to validate Unity-related changes through the Editor, not only by reading source files.

## Basic Workflow

After changing Unity code or assets:

```bash
unity-cli status
unity-cli editor refresh --compile
unity-cli console --type error,warning --stacktrace user
```

If errors appear, fix them and repeat.

## Common Commands

```bash
unity-cli status                                              # Check Unity connection
unity-cli editor refresh                                      # Refresh assets
unity-cli editor refresh --compile                            # Refresh + compile C#
unity-cli console --type error,warning --stacktrace user      # Read console
unity-cli test                                                # Run EditMode tests
unity-cli test --mode PlayMode                                # Run PlayMode tests
unity-cli editor play --wait                                  # Enter Play Mode and wait
unity-cli editor stop                                         # Stop Play Mode
```

## Runtime Validation

Use Play Mode validation when changes affect runtime behavior, scene loading, MonoBehaviour lifecycle, DI, UI binding, animation, physics, or gameplay logic.

```bash
unity-cli editor play --wait
unity-cli console --type error,warning,log --stacktrace user
unity-cli editor stop
```

## Execute Small Unity C# Snippets

Use `exec` for quick inspection only.

```bash
unity-cli exec "return UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().name;"
```

For complex snippets, pipe through stdin:

```bash
echo 'Debug.Log("check"); return null;' | unity-cli exec
```

Do not use `exec` for permanent project logic — edit source files normally.

### Firing `[MenuItem]` diagnostic runners (`FS1/Test/*`)

The FS1 localbackend test runners are `[MenuItem("FS1/Test/...")]` methods (e.g.
`Run LocalFacility Tests`, `Run LocalItemLoad Tests`, `Run Boot DI Smoke`), not NUnit
`[Test]`s, so `unity-cli test` does not run them. Fire them with `menu`, which executes
the item directly and compiles nothing:

```bash
unity-cli console --clear --ignore-version-mismatch
unity-cli menu "FS1/Test/Run LocalFacility Tests" --ignore-version-mismatch
```

**Run the heavy `Run Local* Tests` runners ONE AT A TIME.** They are async
(`menu` returns immediately) and each one hammers the localbackend SQLite backend on
thread-pool threads; firing a second runner before the first prints its
`=== ... N passed, M failed ===` summary makes both touch the same DB files
concurrently and crashes the editor in native code
(`gilzoide-sqlite-net!sqlite3_prepare` via `SaveMigrationRunner.ApplyAsync`).
Poll the console for the summary line of one runner before firing the next.

Prefer `menu` over `exec` here: `exec` compiles the snippet with csc on every call, which
can stall the connector; `menu` has no compile step. The runners are async
(`UniTaskVoid ... .Forget()`), so the call returns immediately — read the outcome from the
console after the run: each logs `=== ... N passed, M failed ===`, and most also stash it in
PlayerPrefs (e.g. `RunBootDiSmoke` writes `dismoke_passed`/`dismoke_failed`,
`RunLocalFacilityTests` writes the string key `FS1.Test.RunLocalFacilityTests.Result`). Poll
`unity-cli console --type log,error` for that summary line rather than blocking on one call.

`Run Boot DI Smoke` needs the live container, so enter Play mode first
(`unity-cli editor play --wait`), wait until `status` shows `playing`, then fire it via
`menu` and `editor stop` when done.

### exec & Connection Quirks

These apply to the `unity-cli` build used in this project:

- **Pass `--ignore-version-mismatch` on every command** (`status`, `exec`, `refresh`, `console`, `reserialize`), not only `status` — the connector can report its version as `unknown` and otherwise refuse to run.
- **Fully-qualify type names inside `exec` snippets.** The `--usings` flag is unreliable (it can fail with "namespaces cannot directly contain members"). Write `UnityEngine.Object.FindObjectOfType<FS1.Views.Login.LoginView>()`, `System.IO.Path.Combine(...)`, etc.
- **`exec` snippet bodies are not `async`** — no top-level `await`. Fire async work with `Cysharp.Threading.Tasks.UniTaskExtensions.Forget(theTask)` and read the outcome from a follow-up `exec`/`console` call (poll the active scene name, or stash a result in `PlayerPrefs` / a static field and read it back).
- **Resolve from a VContainer container** without usings via the extension's full form: `VContainer.IObjectResolverExtensions.Resolve<T>(scope.Container)` (`scope.Container.Resolve<T>()` won't bind without the `using`).
- **`editor play --wait` may return "connection closed before response"** as the editor enters Play Mode (the domain reload drops the connector). This is benign — confirm the editor is playing with a follow-up `status`/`exec`.

## Reserialize Unity YAML Assets

If `.prefab` / `.unity` / `.asset` / `.mat` are edited as text:

```bash
unity-cli reserialize <asset-path>
unity-cli editor refresh
unity-cli console --type error,warning --stacktrace user
```

## Custom Tools

```bash
unity-cli list                                # List built-in + project tools
unity-cli my_custom_tool                      # Run custom tool
unity-cli my_custom_tool --params '{"k":"v"}' # Run with params
```

## Rules

- Always check `unity-cli status` before relying on Unity commands.
- After code changes: refresh + console error check is mandatory before reporting completion.
- **Exit Play Mode before editing scripts or running `editor refresh --compile`** (run `unity-cli editor stop` first). Recompiling while in Play Mode can wedge Unity's domain reload / Localization / Addressables init so it never completes (boot hangs), forcing an editor restart.
- Unity Editor tasks (Inspector wiring, scene edits, component setup, GUID changes) are handled directly via `unity-cli` — never ask the user to do them manually.
