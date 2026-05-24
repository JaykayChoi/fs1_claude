# HudThemeState Removal — Restoration Guide

The HudThemeState light/dark theme system has been removed because all light-theme USS token values were identical to dark-theme values, meaning the system had zero visual effect at runtime. No `.main-hud--light` or `.top-bar--light` USS selectors existed — the C# code toggled CSS classes that had no corresponding style rules.

This document captures the complete architecture so it can be restored when distinct light-theme values are designed.

## Removed Components

### Deleted File

- `FS1/Assets/Scripts/Models/Application/HudThemeState.cs` (+ `.meta`)

### Removed Code

- **MainView.cs**: `IReadOnlyHudThemeState themeState` field, `LightThemeClass` const, `themeState` Construct parameter + assignment, `ValueChanged` subscribe/unsubscribe, `OnThemeChanged` method
- **TopBarView.cs**: `IReadOnlyHudThemeState themeState` field, `LightThemeClass` const, `themeState` Construct parameter + assignment, `ValueChanged` subscribe/unsubscribe, `OnThemeOrOverlayChanged` method, `RefreshThemeClass` method
- **ProjectLifetimeScope.cs**: `HudThemeState` singleton registration (`.As<IReadOnlyHudThemeState>().As<IHudThemeState>().AsSelf()`)
- **OceanLifetimeScope.cs**: `RegisterBuildCallback` that called `resolver.Resolve<IHudThemeState>().SetTheme(HudTheme.Dark)`
- **HomesteadLifetimeScope.cs**: `resolver.Resolve<IHudThemeState>().SetTheme(HudTheme.Light)` inside `RegisterBuildCallback`
- **common.uss**: Updated comment removing `.main-hud--light` reference
- **top-bar.uss**: Updated comment removing `.top-bar--light` reference
- **UI_RULE.md**: Updated rule removing `.main-hud--light` reference

---

## Original Architecture

### Enum

```csharp
namespace FS1.Models.Application
{
    public enum HudTheme
    {
        Dark,
        Light,
    }
}
```

### Interfaces

```csharp
// Read-only facet — consumed by Views that react to theme changes.
public interface IReadOnlyHudThemeState
{
    IReadOnlyReactiveProperty<HudTheme> CurrentTheme { get; }
}

// Writable facet — consumed by Scene LifetimeScopes that set the theme.
public interface IHudThemeState : IReadOnlyHudThemeState
{
    void SetTheme(HudTheme theme);
}
```

### Concrete Class

```csharp
public sealed class HudThemeState : IHudThemeState
{
    private readonly ReactiveProperty<HudTheme> currentTheme =
        new ReactiveProperty<HudTheme>(HudTheme.Dark);

    public IReadOnlyReactiveProperty<HudTheme> CurrentTheme => currentTheme;

    public void SetTheme(HudTheme theme)
    {
        currentTheme.Value = theme;
    }
}
```

---

## DI Wiring

### ProjectLifetimeScope Registration

```csharp
builder.Register<HudThemeState>(Lifetime.Singleton)
    .As<IReadOnlyHudThemeState>()
    .As<IHudThemeState>()
    .AsSelf();
```

### Scene LifetimeScope Theme Setting

**OceanLifetimeScope** — reset to Dark on scene entry:
```csharp
builder.RegisterBuildCallback(resolver =>
{
    resolver.Resolve<IHudThemeState>().SetTheme(HudTheme.Dark);
});
```

**HomesteadLifetimeScope** — flip to Light on scene entry:
```csharp
builder.RegisterBuildCallback(resolver =>
{
    resolver.Resolve<IHudThemeState>().SetTheme(HudTheme.Light);
});
```

---

## View Subscription Pattern

### MainView

```csharp
// Field
private IReadOnlyHudThemeState themeState;
private const string LightThemeClass = "main-hud--light";

// Construct parameter
IReadOnlyHudThemeState themeState
// Assignment
this.themeState = themeState;

// Start — subscribe + initial apply
if (themeState != null)
{
    themeState.CurrentTheme.ValueChanged += OnThemeChanged;
    OnThemeChanged(themeState.CurrentTheme.Value);
}

// OnDestroy — unsubscribe
if (themeState != null)
{
    themeState.CurrentTheme.ValueChanged -= OnThemeChanged;
}

// Handler
private void OnThemeChanged(HudTheme theme)
{
    hudRoot?.EnableInClassList(LightThemeClass, theme == HudTheme.Light);
}
```

### TopBarView

```csharp
// Field
private IReadOnlyHudThemeState themeState;
private const string LightThemeClass = "top-bar--light";

// Construct parameter
IReadOnlyHudThemeState themeState
// Assignment
this.themeState = themeState;

// Start — subscribe + initial apply
if (themeState != null)
{
    themeState.CurrentTheme.ValueChanged += OnThemeOrOverlayChanged;
}
RefreshThemeClass();

// OnDestroy — unsubscribe
if (themeState != null)
{
    themeState.CurrentTheme.ValueChanged -= OnThemeOrOverlayChanged;
}

// Handler — delegates to RefreshThemeClass
private void OnThemeOrOverlayChanged(HudTheme theme)
{
    RefreshThemeClass();
}

// Effective theme logic: overlay HUDs force Dark regardless of scene theme
private void RefreshThemeClass()
{
    bool overlayActive = overlayState != null && overlayState.IsActive.Value;
    bool sceneLight = themeState != null
        && themeState.CurrentTheme.Value == HudTheme.Light;
    bool effectiveLight = sceneLight && !overlayActive;
    topBarRoot?.EnableInClassList(LightThemeClass, effectiveLight);
}
```

The `OnOverlayActiveChanged` method also called `RefreshThemeClass()` so the TopBar reverted to Dark whenever an overlay HUD (Port/Inn/Trade) was active.

---

## USS Class Names

| Class | Applied to | Purpose |
|-------|-----------|---------|
| `.main-hud--light` | `#main-hud` root element | Light theme variant for MainView |
| `.top-bar--light` | `#top-bar` root element | Light theme variant for TopBarView |

These classes were toggled via `EnableInClassList` from C#. No USS selectors for these classes existed at the time of removal — they had no visual effect.

---

## USS Token Override Slots

When restoring, create USS rules that override tokens on these selectors. The tokens that should differ between dark and light themes (values below are the dark defaults from `common.uss` `:root` and `top-bar.uss` `.top-bar`):

### MainView (`.main-hud--light`)

| Token | Dark Value | Light Value (design TBD) |
|-------|-----------|-------------------------|
| `--ink` | `rgb(255, 255, 255)` | TBD |
| `--ink-dim` | `rgb(180, 170, 155)` | TBD |
| `--ink-muted` | `rgb(120, 112, 100)` | TBD |
| `--card-bg` | `rgb(20, 16, 12)` | TBD |
| `--card-border` | `rgba(230, 200, 120, 0.32)` | TBD |
| `--gold` | `#f3c44a` | TBD |
| `--divider` | `rgba(210, 190, 140, 0.18)` | TBD |

### TopBarView (`.top-bar--light`)

| Token | Dark Value | Light Value (design TBD) |
|-------|-----------|-------------------------|
| `--top-bar-item-bg` | `rgb(20, 16, 12)` | TBD |
| `--top-bar-card-border` | `rgba(230, 200, 120, 0.32)` | TBD |
| `--top-bar-card-border-hi` | `rgba(255, 230, 150, 0.72)` | TBD |
| `--top-bar-ink` | `rgb(255, 255, 255)` | TBD |
| `--top-bar-ink-dim` | `rgb(154, 142, 120)` | TBD |
| `--top-bar-ink-muted` | `rgb(94, 86, 72)` | TBD |
| `--top-bar-gold` | `rgb(243, 196, 74)` | TBD |

---

## Step-by-Step Restoration Guide

1. **Recreate `HudThemeState.cs`** in `Models/Application/` with the enum, both interfaces, and sealed class (code above).

2. **Register in `ProjectLifetimeScope.Configure`** (before PortHud registrations):
   ```csharp
   builder.Register<HudThemeState>(Lifetime.Singleton)
       .As<IReadOnlyHudThemeState>()
       .As<IHudThemeState>()
       .AsSelf();
   ```

3. **Set theme in scene LifetimeScopes**:
   - `OceanLifetimeScope.Configure`: add `RegisterBuildCallback` that resolves `IHudThemeState` and calls `SetTheme(HudTheme.Dark)`.
   - `HomesteadLifetimeScope.Configure`: add `SetTheme(HudTheme.Light)` inside the existing `RegisterBuildCallback`.

4. **Wire MainView**:
   - Add `private IReadOnlyHudThemeState themeState;` field.
   - Add `private const string LightThemeClass = "main-hud--light";`.
   - Add `IReadOnlyHudThemeState themeState` parameter to `Construct` + assign.
   - Subscribe in `Start`, unsubscribe in `OnDestroy`, add `OnThemeChanged` handler.

5. **Wire TopBarView**:
   - Add `private IReadOnlyHudThemeState themeState;` field.
   - Add `private const string LightThemeClass = "top-bar--light";`.
   - Add `IReadOnlyHudThemeState themeState` parameter to `Construct` + assign.
   - Subscribe in `Start`, unsubscribe in `OnDestroy`.
   - Add `OnThemeOrOverlayChanged` and `RefreshThemeClass` methods.
   - Call `RefreshThemeClass()` at end of `OnOverlayActiveChanged`.

6. **Create USS selectors** with actual distinct values:
   - In `main-view.uss`: add `.main-hud--light { ... }` with light-theme token overrides.
   - In `top-bar.uss`: add `.top-bar--light { ... }` with light-theme token overrides.

7. **Add `using FS1.Models.Application;`** to `OceanLifetimeScope.cs` (MainView and TopBarView already have it for other types).

---

## Design Considerations

- The theme system used `EnableInClassList` to toggle USS class modifiers. This is the recommended UI Toolkit pattern (keeps USS as single source of truth, observable in UXML Inspector).
- TopBarView had special overlay-aware logic: when an overlay HUD (Port/Inn/Trade) is active, the TopBar always uses Dark theme regardless of scene default, because overlay surfaces use dark chrome.
- The `IReadOnlyHudThemeState` / `IHudThemeState` split follows the project's standard read/write interface pattern (see `CLIENT_RULE.md` Application State section).
- New scenes that want a non-default theme must call `SetTheme` in their LifetimeScope's `RegisterBuildCallback`.
- Consider whether the theme system should also affect popup views, or remain scoped to MainView and TopBarView only.
