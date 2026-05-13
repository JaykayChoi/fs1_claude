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
