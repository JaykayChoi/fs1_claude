---
name: unity-cli
description: "Control Unity Editor from the terminal using unity-cli. TRIGGER on any mention of '유니티', 'unity', 'Unity' in user messages — whether asking to implement features, fix bugs, create scenes, test gameplay, or any Unity-related work. After writing or editing C# scripts in FS1/, always use unity-cli to refresh, compile, and check for errors before reporting completion. Also triggers on: compilation check, play mode, run/test game, screenshot, console logs, create scene, create GameObject."
---

# Unity CLI

unity-cli is a command-line tool that controls Unity Editor via HTTP. The Unity connector package runs an HTTP server inside the editor, and the CLI sends commands to it.

## Prerequisites

- Unity Editor must be open with the project loaded
- `com.youngwoocho02.unity-cli-connector` package installed in the Unity project
- `unity-cli` binary installed on the system

## Command Reference

### Check Compilation Errors

```bash
unity-cli console --type error
unity-cli console --type error --stacktrace short
unity-cli console --type error,warning --lines 10
```

Use `--stacktrace short` for filtered stack traces, `full` for raw traces.

### Refresh and Compile

After writing or editing C# scripts, refresh Unity to trigger recompilation:

```bash
unity-cli refresh_unity --compile request
```

Then wait a few seconds and check for errors:

```bash
sleep 3 && unity-cli console --type error
```

Note: `refresh_unity` may return `"connection closed before response"` — this is normal during recompilation. Just wait and check errors after.

### Play Mode

```bash
unity-cli editor play          # Enter play mode
unity-cli editor play --wait   # Enter and wait for it to start
unity-cli editor stop          # Exit play mode
unity-cli editor pause         # Pause play mode
```

### Execute C# Code

Run arbitrary C# inside Unity Editor. Use `return` to get output.

```bash
# Simple expression
unity-cli exec "return Application.dataPath;"

# Create GameObjects
unity-cli exec "var go = new GameObject(\"MyObject\"); return go.name;"

# Create and save a scene
unity-cli exec "
var scene = UnityEditor.SceneManagement.EditorSceneManager.NewScene(
    UnityEditor.SceneManagement.NewSceneSetup.DefaultGameObjects,
    UnityEditor.SceneManagement.NewSceneMode.Single);
var go = new GameObject(\"Player\");
go.AddComponent<MyNamespace.MyComponent>();
Camera.main.backgroundColor = Color.black;
UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene, \"Assets/Scenes/MyScene.unity\");
return \"Done\";
"

# Add using directives for custom namespaces
unity-cli exec --usings "MyGame.Core,MyGame.UI" "return typeof(GameManager).Name;"
```

Important: Scripts must be compiled before `exec` can reference them. If you get a compile error about missing types, run `refresh_unity --compile request` first and wait.

### Screenshots

```bash
unity-cli screenshot                                    # Scene view, default size
unity-cli screenshot --view game                        # Game view
unity-cli screenshot --view game --width 1280 --height 720
unity-cli screenshot --output_path "Screenshots/test.png"
```

### Run Tests

```bash
unity-cli run_tests --mode EditMode
unity-cli run_tests --mode PlayMode
unity-cli run_tests --mode EditMode --filter "MyNamespace.MyTestClass"
```

### Console Logs

```bash
unity-cli console                              # All logs
unity-cli console --type error                 # Errors only
unity-cli console --type log --lines 5         # Last 5 log entries
unity-cli console --clear true                 # Clear console
```

### Menu Items

```bash
unity-cli menu "File/Save Project"
unity-cli menu "Assets/Refresh"
```

### Profiler

```bash
unity-cli profiler --action status
unity-cli profiler --action enable
unity-cli profiler --action hierarchy              # Last frame
unity-cli profiler --action hierarchy --depth 2    # 2 levels deep
```

## Common Workflows

### After Writing/Editing C# Scripts

1. `unity-cli refresh_unity --compile request`
2. Wait 3-5 seconds
3. `unity-cli console --type error`
4. If no errors, proceed. If errors, fix and repeat.

### Creating a Test Scene Programmatically

1. Write the MonoBehaviour script
2. `unity-cli refresh_unity --compile request` — wait for compilation
3. `unity-cli exec` to create scene, add GameObjects, attach components, save
4. `unity-cli editor play` to test

### Debugging Runtime Issues

1. `unity-cli console --clear true` — clear old logs
2. `unity-cli editor play`
3. Let it run, then: `unity-cli console --type error --stacktrace short`
4. `unity-cli editor stop`

## Related Knowledge Skills

When this skill triggers, also load the relevant knowledge skill based on the task:

| Task | Load Skill |
|------|-----------|
| UI Toolkit work (UXML, USS, VisualElement) | `/unity-dev-toolkit:unity-uitoolkit` |
| UGUI vs UI Toolkit selection | `/unity-dev-toolkit:unity-ui-selector` |
| New script template generation | `/unity-dev-toolkit:unity-template-generator` |
| C# script quality validation | `/unity-dev-toolkit:unity-script-validator` |
| Scene performance analysis | `/unity-dev-toolkit:unity-scene-optimizer` |
| Unity Test Framework execution / result analysis (EditMode/PlayMode) | `/unity-dev-toolkit:unity-test-runner` |
| Compile error diagnosis (when root cause is unclear even after `unity-cli refresh`) | `/unity-dev-toolkit:unity-compile-fixer` |
<!-- | ECS/DOTS patterns | `/game-development:unity-ecs-patterns` | -->

Always load the matching knowledge skill BEFORE starting implementation. Multiple skills can be loaded if the task spans several areas.

## Related Agents (delegate via Agent tool)

For deeper, multi-file Unity work, delegate to a specialist agent instead of doing it inline. Pass relevant file paths and findings in the prompt — agents do not auto-load project rules.

| Situation | Agent (`subagent_type`) | Why |
|------|------|-----|
| New game system / module design, folder structure / namespace / dependency organization | `unity-dev-toolkit:unity-architect` | System design + project structure specialist (read-only) |
| Frame drop / draw call / memory and other performance issue diagnosis and improvement | `unity-dev-toolkit:unity-performance` | Unity Profiler-oriented optimization (rendering, batching, GC) |
| Legacy script refactoring, design pattern application, code duplication removal | `unity-dev-toolkit:unity-refactor` | Code quality / testability improvement specialist |

Routing principles:
- **Simple read/edit work** → handle directly in the current session (delegation overhead is larger).
- **Design / refactor / optimization spanning 3+ files** → delegate to the agents above.
- **Pure knowledge lookups** (UI Toolkit syntax, script validation rules, etc.) → load the Knowledge Skill above.

## Gotchas

- **Input System**: This project uses the new Input System package. Use `UnityEngine.InputSystem` (Keyboard.current, Mouse.current) instead of the legacy `UnityEngine.Input` class.
- **Connection closed before response**: Normal for `refresh_unity` and `exec` during recompilation. Just wait and check results after.
- **exec timeout**: Complex operations may take time. If exec fails, try simpler steps.
- **Newly written scripts**: Must compile before `exec` can reference their types. Always refresh first.
