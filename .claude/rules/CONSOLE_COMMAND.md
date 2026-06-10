---
paths:
  - "FS1/Assets/Scripts/Game/DebugTools/**/*.cs"
---

# Debug Console Subsystem

In-game console toggled with backtick (`` ` ``). Dev-only — every file under
`FS1/Assets/Scripts/Game/DebugTools/` is wrapped in
`#if UNITY_EDITOR || DEVELOPMENT_BUILD` and stripped from release builds.
The guard must sit at the **very top of the file, above the `using` directives** —
a `using FS1.Game.DebugTools.*;` left outside the guard breaks release player
builds with CS0234 because the namespace itself vanishes when its types are
compiled out. Likewise, production code referencing `ConsoleCommand` (e.g.
`CameraFollow`'s IsOpen input guard) must wrap that reference in the same `#if`.

The grid overlay component used by `grid` / `infotile` lives at
`Game/World/Homestead/ConsoleCommandGridOverlay.cs` and is NOT dev-gated:
`FacilityEditController` draws it during facility edit mode in production.

## Architecture

```
FS1/Assets/Scripts/Game/DebugTools/
├── ConsoleCommand.cs                   # MonoBehaviour: UI Toolkit + input + dispatch only
├── ConsoleCommandHistory.cs            # per-machine history persistence
└── Console/
    ├── SceneScope.cs                   # [Flags] enum
    ├── IConsoleCommand.cs              # Name, Aliases, Usage, Description, Scope, ExecuteAsync
    ├── ConsoleCommandContext.cs        # per-execute value object (Log, CurrentScope, Registry)
    ├── IConsoleCommandRegistry.cs      # AvailableIn / TryExecuteAsync
    ├── ConsoleCommandRegistry.cs       # dictionary index + scope-gated dispatch
    ├── IConsoleSceneObserver.cs        # OnActiveSceneChanged(from, to) - string-only payload (test-friendly)
    ├── IConsoleTickable.cs             # Tick(unscaledTime, unscaledDeltaTime)
    ├── ConsoleSceneObserver.cs         # IInitializable - the ONLY SceneManager.activeSceneChanged subscriber
    ├── ConsoleCommandHelpers.cs        # FindPlayer / GetQvColliderTilemap / SetPlayerInputEnabled (internal static)
    ├── Commands/                       # one sealed *Command per file (auto-registered)
    └── Features/                       # I*Feature + impl; owns scene-bound state for stateful commands
```

Console UI is a Persistent HUD: registered in `ProjectLifetimeScope.RegisterDebugConsole`
as `Lifetime.Scoped + .DontDestroyOnLoad()` (ToastMsg pattern), eager-resolved in
`RegisterBuildCallback` so it works from Bootstrap onward in every scene.

## Add a stateless command

One file under `Commands/`. No DI or registration edits — the reflection scan in
`ProjectLifetimeScope.RegisterDebugConsole` picks it up at boot.

```csharp
public sealed class FooCommand : IConsoleCommand
{
    private static readonly IReadOnlyList<string> NoAliases = new string[0];
    public string Name => "foo";
    public IReadOnlyList<string> Aliases => NoAliases;
    public string Usage => "foo <arg>";
    public string Description => "...";
    public SceneScope Scope => SceneScope.Homestead;

    public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
    {
        ctx.Log("...");
        return UniTask.CompletedTask;
    }
}
```

Constructor injection is allowed (services from `ProjectLifetimeScope`) — but DO
NOT ctor-inject `IConsoleCommandRegistry`. That forms a `Registry → IEnumerable<IConsoleCommand>
→ FooCommand → Registry` cycle that crashes the boot eager-resolve. Read it from
`ctx.Registry` if needed (the `HelpCommand` pattern).

## Add a stateful command (owns scene-bound state)

Singleton commands MUST NOT directly hold Unity GameObjects, polling booleans, or
references that die with a scene. The persistent-singleton lifetime turns Unity's
fake-null into a recurring footgun. Split into:

1. `Console/Features/IFooFeature.cs` — interface (`bool IsEnabled`, `SetEnabled(bool, Action<string> log)`).
2. `Console/Features/FooFeature.cs` — `sealed class : IFooFeature, IConsoleSceneObserver`
   (and `IConsoleTickable` if it needs per-frame work). The Feature owns the
   `GameObject` / bool / float state. `OnActiveSceneChanged` resets that state.
3. `Console/Commands/FooCommand.cs` — stateless adapter, ctor-injects `IFooFeature`,
   forwards toggle to `feature.SetEnabled(...)`.
4. Register the Feature in `ProjectLifetimeScope.RegisterDebugConsole`:

```csharp
builder.Register<FooFeature>(Lifetime.Singleton)
    .As<IFooFeature>()
    .As<IConsoleSceneObserver>()      // for scene-change reset
    .As<IConsoleTickable>();          // if it needs Update
```

Existing examples: `CollisionOverlayFeature`, `ColliderVisualizerFeature`, `PosLogFeature`.

## SceneScope semantics

`[Flags]` enum with `Homestead = 1`, `Ocean = 2`, `Login = 4`, `Bootstrap = 8`,
`Any = Homestead | Ocean | Login | Bootstrap`.

**Two distinct uses, both routed through the same enum:**

- A `Command.Scope` may be any combination (use `Any` for scene-agnostic commands).
- `ConsoleCommand.CurrentSceneScope()` returns the *current* scene as a **single
  flag** — never `Any`, never `None`. Unknown scenes resolve to `Bootstrap` (safest
  default: only `Any`-tagged commands surface).

The filter everywhere is `(command.Scope & ctx.CurrentScope) != 0`. Equality
checks against `SceneScope.Ocean` etc. work today only because of the single-flag
invariant — **always use bitmask AND** when branching on `ctx.CurrentScope` so
the code is robust if the invariant ever shifts.

Scope is enforced both by `HelpCommand` (filtered listing) and by
`ConsoleCommandRegistry.TryExecuteAsync` (rejected execution with a user-visible
"'X' is not available in {scope}." log). Commands that hit authenticated server
endpoints (e.g. cheats) must NOT have `Scope = Any` — they must include only
gameplay scopes so pre-login dispatch is blocked.

## Cross-scene state policy

Scene-bound state on a Feature MUST reset in `OnActiveSceneChanged`. Typical
shapes:
- `GameObject` ref → set to `null` (Unity already destroyed the GO with the
  scene; clearing the C# ref makes the next toggle build fresh).
- toggle `bool` → set to `false` so the next scene starts neutral.
- per-frame log delegate (`Action<string>`) → set to `null` to avoid keeping a
  closure on a scene-tied output sink.

`ConsoleSceneObserver` is the ONE place that touches
`SceneManager.activeSceneChanged`. It's registered with `RegisterEntryPoint` so
`Initialize()` fires at boot (DI_GUIDE §7 Rule 4 — the lazy-singleton
ctor-subscription anti-pattern is the reference incident this avoids).

## Per-frame work

Implement `IConsoleTickable` and let `ConsoleCommand.Update` fan out to you. The
tick uses `Time.unscaledTime` / `Time.unscaledDeltaTime` so debug polling keeps
running through pause / hit-stop / `timeScale` changes. Features must early-out
on `!enabled` to keep the fan-out cheap.

## DI rules summary (also covered by `.claude/rules/DI_GUIDE.md`)

- Command and Feature ctors take only interfaces / classes from the container —
  no primitives, no `string`, no default values (DI_GUIDE Rules 1–2).
- Ctors store deps only — no event subscription, no scene lookup, no I/O
  (DI_GUIDE Rule 3). Subscription belongs in `IInitializable.Initialize()`,
  guaranteed to fire by `RegisterEntryPoint`.
- `ConsoleCommand` MonoBehaviour is `Lifetime.Scoped` matching the ToastMsg
  persistent-HUD precedent. Do NOT also `RegisterComponentInHierarchy<ConsoleCommand>`
  in any scene scope — that double-instantiates.

## IL2CPP / Managed Code Stripping

Reflection-discovered commands and Features are preserved by `Assets/link.xml`
via `<namespace fullname="FS1.Game.DebugTools.Console.Commands" preserve="all"/>`
and the Features namespace. Glob patterns (`Commands.*`) are NOT supported on
`<type fullname="...">` — use `<namespace>` if widening preservation.

Project today has zero `.asmdef` under `FS1/Assets/Scripts/`, so the link.xml
`<assembly fullname="Assembly-CSharp">` clause is correct. If asmdefs are
introduced later, the assembly clause must change to match — otherwise IL2CPP
silently strips every command from DEVELOPMENT_BUILD player builds.
