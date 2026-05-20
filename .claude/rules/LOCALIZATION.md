---
paths:
  - "FS1/Assets/Scripts/Views/**/*.cs"
  - "FS1/Assets/Scripts/UI/**/*.cs"
  - "FS1/Assets/Scripts/ViewModels/**/*.cs"
  - "**/*.uxml"
  - "**/*.uss"
  - "FS1/Assets/Prefabs/**/*.prefab"
  - "FS1/Assets/Localization/**"
  - "FS1/Assets/Editor/CmsRawData/**"
---

# Text & Localization

## General

- Use Unity dynamic SDF for CJK.
- Never hardcode display strings in UXML or C#.
- Keep text elements flexibly sized.

## Font Policy

Primary font: **Noto Sans KR** (SIL OFL). Korean is the source language; this font covers KR + Latin and extends naturally to JP/SC/TC via fallback.

Asset layout under `Content/Shared/Art/Fonts/`:

| Folder | Purpose |
|--------|---------|
| `Source/Noto/` | Source `.otf` files (Thin/Light/DemiLight/Regular/Medium/Bold/Black) + `OFL.txt` |
| `TMP/` | TMP Font Assets per weight (`NotoSansKR_TMP_{Weight}.asset`). Primary: `NotoSansKR_TMP_Regular.asset` |
| `UITK/` | TextCore FontAssets per weight (`NotoSansKR_UITK_{Weight}.asset`) + `Game_UITK_TextSettings.asset` (PanelTextSettings). Primary: `NotoSansKR_UITK_Regular.asset` |
| `Fallbacks/` | Reserved for future JP/SC/TC/symbols fallback assets |

Weight table: The `Regular` asset is the canonical entry point for both TMP and UITK. Its `fontWeightTable` maps CSS-style weight values to the matching weight asset:

| Weight | TMP/UITK asset |
|--------|---------------|
| 100 | `..._Thin` |
| 300 | `..._Light` |
| 400 (Default) | `..._Regular` |
| 500 | `..._Medium` |
| 700 (Bold) | `..._Bold` |
| 900 | `..._Black` |
| 350 (DemiLight) | Available as a separate asset; not on the standard weight table — assign explicitly when needed |

So `<b>...</b>` in TMP rich text or `font-weight: bold` in USS automatically resolves to the Bold asset's real glyphs (no fake-bold).

Wiring:

- **UI Toolkit:** `DefaultPanelSettings.asset → textSettings = Game_UITK_TextSettings.asset → defaultFontAsset = NotoSansKR_UITK_Regular`. USS files MUST NOT hardcode `-unity-font` or `font-family` unless overriding for a specific design reason.
- **UGUI / TMP:** `TMP Settings.asset → m_defaultFontAsset = NotoSansKR_TMP_Regular`. Every `TextMeshProUGUI` component on prefabs MUST set an explicit `font` (`{fileID: 0}` is forbidden — renders tofu when default font lacks the glyph) and its `m_sharedMaterial` MUST point at the font asset's sub-asset material.

Atlas strategy: **Dynamic SDF + multi-atlas** during development. CMS/operational/user-input text must remain on a Dynamic-mode fallback even after a Static subset is built. Pre-release, a Static SDF subset can be baked from the localization tables for the production primary; Dynamic stays as fallback.

Do not rely on OS system-font fallback for production rendering — keep it as a last-resort safety net only. Per-platform availability and rendering details differ.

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

---

# Localization Workflow (Editor)

How to gather Korean source text and import English translations for CMS data.

## TL;DR

Always run as part of `Cms full` (runner). Manual flow:

1. **Gather KO** — Unity menu `Localization > 1. Gather KO from CMS & Export CSV`
   - Reads CSV in `Assets/Editor/CmsRawData/`, writes KO entries into `CMS_ko.asset`
   - When KO source changed, the matching EN entry is **cleared** (forces re-translation)
   - Writes `Assets/Localization/translation-export.csv` with columns: `key, ko_text, en_text`
2. Translator fills empty `en_text` rows in the CSV.
3. **Import EN** — Unity menu `Localization > 2. Import EN Translation from CSV`
   - Empty `en_text` rows are skipped (existing translations preserved)

## Key Format

So translators can identify what they're translating:

- Single text field: `{struct}_{No}_{field}` — e.g. `item_1001_name`
- Array text field: `{struct}_{No}_{field}_{index}` — e.g. `enum_text_1_texts_3`

## Notes

- KO display does NOT depend on Gather — `XxxSource` raw CSV value is fallback. Gather only matters when EN translations are needed.
- If KO display looks wrong, run Gather to refresh `CMS_ko.asset` from current CSV.
- Bootstrap awaits `LocalizationSettings.InitializationOperation.Task` before `CmsManager.Initialize()` — do not access CMS data before Bootstrap completes.
