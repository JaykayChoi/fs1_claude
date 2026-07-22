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
- Keep text elements flexibly sized.
- **Every display string must be localized.** If the text is not CMS data (`row.Name`, `row.GetLocalizedTexts(...)`, etc.) — i.e. it originates in C# or UXML — register a **KO + EN** entry in the right String Table *before* using it and reference the key only. Never leave a hardcoded KO/EN literal, a UXML `text="..."` display string, or a `ResolveLoc(key, "한글")`-style literal fallback in code. Registering non-CMS text is Claude's job — add it via an idempotent `Editor/Localization/Add*LocEntries.cs` one-shot (copy `AddGuardLocEntries`) run from its `FS1/Localization/...` menu; never hand-edit the table `.asset` YAML. Wait on the user only when genuine CMS data (`Editor/CmsRawData/*.csv`) is missing — never for a code-origin string.
    - `CommonUI` — static UI text: button labels, dialog copy, general screen text.
    - `ConstraintMessage` — client-guard toasts: the message shown when the client pre-blocks an action the server/localbackend authority would reject.

## Font Policy

Primary font: **Noto Sans KR** (SIL OFL). Korean is the source language; this font covers KR + Latin and extends naturally to JP/SC/TC via fallback.

Asset layout under `Content/Shared/Art/Fonts/`:

| Folder | Purpose |
|--------|---------|
| `Source/Noto/` | Source `.otf` files (Thin/Light/DemiLight/Regular/Medium/Bold/Black) + `OFL.txt` |
| `TMP/` | TMP Font Assets per weight (`NotoSansKR_TMP_{Weight}.asset`). Primary: `NotoSansKR_TMP_Regular.asset` |
| `UITK/` | TextCore FontAssets per weight (`NotoSansKR_UITK_{Weight}.asset`) + `Game_UITK_TextSettings.asset` (PanelTextSettings). Primary: `NotoSansKR_UITK_Regular.asset` |
| `Fallbacks/` | Reserved for future JP/SC/TC/symbols fallback assets |

Weight table: the `Regular` asset is the canonical entry point for both TMP and UITK; its `fontWeightTable` maps CSS-style weights to the matching weight asset — 100→Thin, 300→Light, 400 (default)→Regular, 500→Medium, 700 (bold)→Bold, 900→Black. DemiLight (350) is a separate asset off the standard table — assign explicitly when needed. So `<b>...</b>` in TMP rich text or `font-weight: bold` in USS automatically resolves to the Bold asset's real glyphs (no fake-bold).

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

**Locale-change refresh — base classes auto-handle**: `HudViewBase` and `PopupViewBase` auto-subscribe to `CmsLocalization.LocaleChanged`; derived views only override `OnLocaleChanged()`. Firing rules (HUD: regardless of visibility; popup: only while open) and the context-id re-bind pattern: doc comments on `OnLocaleChanged` in `FS1/Assets/Scripts/Core/Navigation/HudViewBase.cs` / `FS1/Assets/Scripts/Core/Popup/PopupViewBase.cs`.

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

## B2. Code-driven message tables (toasts, constraints)

Some string tables are looked up imperatively from C# by an explicit key — not designer-bound via `LocalizedString`, and not CMS-row-keyed. They go through `CmsLocalization.Get(table, key, fallback)` (synchronous; returns the fallback when the entry or table is missing). Current tables:

- **`ServerError`** — one entry per `EErrorCode` (keyed by the code's `CodeStr`). `ServerErrorService` toasts `CmsLocalization.Get("ServerError", codeStr, codeStr)` when a go server/localbackend reject reaches the client error path. Adding a new `handle:toast` error code → add its `CodeStr` entry here so the player sees a reason instead of the raw code string.
- **`ConstraintMessage`** — client-side guard messages: the text shown when the CLIENT blocks an action the go server/localbackend authority would otherwise reject, so no doomed request is sent (e.g. `Loc_CannotPlace`, `Loc_AlreadyProducing`, `Loc_OutputUncollected`).

**Client-guard convention.** When a client UI action could provoke a server reject, block it on the client and toast a `ConstraintMessage` entry instead of round-tripping into a `ServerError` toast. The ViewModel decides (a pure method returning the `ConstraintMessage` key, or null when allowed); the View shows `ToastMsg.Show(CmsLocalization.Get("ConstraintMessage", key, key))`. The backend stays authoritative for cases the client cannot fully model. Reference: `ProductionPopupViewModel.GetChangeProductionBlockKey` + `ProductionPopupView.OnProduceClicked`. Add a new key (KO + EN) to the `ConstraintMessage` table for each new guard.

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
