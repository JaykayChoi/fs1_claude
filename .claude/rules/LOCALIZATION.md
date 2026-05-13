---
paths:
  - "FS1/Assets/Scripts/Views/**/*.cs"
  - "FS1/Assets/Scripts/UI/**/*.cs"
  - "FS1/Assets/Scripts/ViewModels/**/*.cs"
  - "**/*.uxml"
---

# Text & Localization

## General

- Use Unity dynamic SDF for CJK.
- Never hardcode display strings in UXML or C#.
- Keep text elements flexibly sized.

## Two systems (hybrid)

| Text source | System | Reason |
|---|---|---|
| **CMS data** (item names, descriptions, enum_text, …) | `CmsLocalization` (custom) | Synchronous API for computed properties; row-based keys; thousands of entries — memory-efficient |
| **Static UI text** (button labels, dialogs, "Confirm"/"Cancel") | `LocalizedString` (Unity official) | Designer-friendly Inspector binding; auto-refresh on locale change |

Both systems share the same `LocalizationSettings` / locale.

## A. CMS text — usage

For schema fields with `type: text` or `type: text.array`, codegen produces locale-aware accessors:

- **Single text** (`type: text`): use `row.Name` — returns localized text. The raw Korean source is at `row.NameSource` (don't use directly).
- **Array text** (`type: text.array`): use the helper `row.GetLocalizedTexts(index)`. The raw `List<string>` is at `row.Texts` (only when source is genuinely needed).

Convenience helper for enum display strings:

```csharp
string label = CmsEx.GetLocalizedEnumText(nameof(EConstructCategory), (int)cat);
```

**Wrong patterns**:

```csharp
label.text = item.NameSource;             // bypasses localization
label.text = enumTextRow.Texts[index];    // raw KO
private string cached = item.Name;        // stale on locale change
```

**Locale-change refresh — base classes auto-handle**: `HudViewBase` and `PopupViewBase` auto-subscribe to `CmsLocalization.LocaleChanged`. Derived views only need to override `OnLocaleChanged()`.

- `HudViewBase.OnLocaleChanged` fires regardless of HUD visibility.
- `PopupViewBase.OnLocaleChanged` fires only while the popup is open.
- For popups that take a context id, store it in `OpenPopup(...)` and re-initialize/bind its factory-created ViewModel inside `OnLocaleChanged`.

## B. Static UI text — usage

For `LocalizedString` (e.g. `Loc_Storage` in the `CommonUI` table):

```csharp
[SerializeField] private LocalizedString confirmLabel;

void OnEnable()  => confirmLabel.StringChanged += OnConfirmChanged;
void OnDisable() => confirmLabel.StringChanged -= OnConfirmChanged;
private void OnConfirmChanged(string value) => button.text = value;
```

`StringChanged` fires on subscription and on every locale change.

**UGUI binding**: add `LocalizeStringEvent` component, pick table+entry in Inspector, wire `OnUpdateString` to `Text.SetText`.

**One-shot lookup** (logs, non-UI):

```csharp
string msg = LocalizationSettings.StringDatabase.GetLocalizedString("CommonUI", "common.confirm");
```

## C. Locale switching

```csharp
LocalizationSettings.SelectedLocale = LocalizationSettings.AvailableLocales.GetLocale("en"); // or "ko"
```

This raises `LocalizedString.StringChanged`, `LocalizeStringEvent`, and `CmsLocalization.LocaleChanged`.
