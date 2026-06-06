# CMS Localization Guide

Source: `FS1/Assets/Scripts/Editor/Cms/CmsLocalizationGather.cs`

---

## Menu 1 — Gather KO from CMS & Export CSV

**Unity menu path:** `Localization > 1. Gather KO from CMS & Export CSV`

Reads all CMS CSV files, populates the KO StringTable, and exports a bilingual CSV for translation.

### Prerequisites

- CMS CSVs must exist at `Assets/Editor/CmsRawData/` — run `CMS > Import All CSV` first.
- A `StringTableCollection` named `"CMS"` must exist with both `ko` and `en` locale tables.

### What it does

**Phase 1 — Collect (key, ko_text) from CMS CSVs**

| CSV file | Column(s) harvested | Key pattern |
|---|---|---|
| `ChatCategory.csv` | Name | `chat_category_{No}_name` |
| `Dialogue.csv` | Content | `dialogue_{No}_content` |
| `Item.csv` | Name | `item_{No}_name` |
| `Item.csv` | DescriptionText | `item_{No}_description_text` |
| `Item.csv` | TooltipNameText | `item_{No}_tooltip_name_text` |
| `Item.csv` | TooltipDescriptionText | `item_{No}_tooltip_description_text` |
| `Item.csv` | BroadcastingText | `item_{No}_broadcasting_text` |
| `Mail.csv` | Title | `mail_{No}_title` |
| `Mail.csv` | Body | `mail_{No}_body` |
| `Mail.csv` | SenderName | `mail_{No}_sender_name` |
| `MainQuest.csv` | Desc | `main_quest_{No}_desc` |
| `Port.csv` | Name | `port_{No}_name` |
| `Region.csv` | Name | `region_{No}_name` |
| `EnumText.csv` | Texts (array) | `enum_text_{No}_texts_{index}` |

**Phase 2 — Update KO StringTable**

| State | Action on KO entry | Action on EN entry |
|---|---|---|
| Key not in table | Added | — |
| KO text changed | Updated | **Cleared** (marks for re-translation) |
| KO text unchanged | No-op | No-op |

**Phase 3 — Export CSV**

Writes `Assets/Localization/translation-export.csv` with header `key,ko_text,en_text`.  
Existing EN translations are preserved unless Phase 2 cleared them due to a KO change.

### Output

- KO StringTable updated and saved.
- `Assets/Localization/translation-export.csv` written (overwritten each run).

---

## Menu 2 — Import EN Translation from CSV

**Unity menu path:** `Localization > 2. Import EN Translation from CSV`

Reads completed EN translations from the export CSV and writes them into the EN StringTable.

### Prerequisites

- `Assets/Localization/translation-export.csv` must exist — run Menu 1 first.
- Translator fills in the `en_text` column for each row.

### What it does

1. Reads `Assets/Localization/translation-export.csv` (UTF-8).
2. Skips the header row and any blank rows.
3. For each row where `en_text` is non-empty:
   - If the key already exists in the EN StringTable → updates the value.
   - If the key does not exist → adds a new EN entry.
4. Rows with an empty `en_text` are skipped (logged as "Skipped").
5. Saves EN StringTable and SharedData.

### Output

- EN StringTable updated and saved.
- Console log: `[Localization] EN import complete. Updated: N, Skipped (empty): M`

---

## Typical Workflow

```
1. CMS > Import All CSV              (populate CmsRawData CSVs from Excel)
2. Localization > 1. Gather KO       (sync KO table, export translation CSV)
3. <fill en_text in translation-export.csv>
4. Localization > 2. Import EN       (write EN translations into StringTable)
```

Re-run steps 2–4 whenever CMS data changes. Step 2 automatically clears stale EN entries for rows whose KO text changed.

---

## Batch Mode Entry Point

`CmsLocalizationGather.GatherAndExportBatchMode()` is the headless equivalent of Menu 1. It is called from the CI/batch pipeline runner and suppresses the error dialog (uses `Debug.LogError` instead).
