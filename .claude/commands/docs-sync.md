Sync the `docs/` HTML documentation with the current state of source `.md` files.

Compare the manifest (`docs/.manifest.json`) against the current filesystem and process only **new / changed / deleted** documents. If anything changed, regenerate `docs/index.html` at the end. Output is Korean-language HTML for human readability.

## Output layout

- Source `<repo>/<path>/foo.md` → HTML `<repo>/docs/<path>/foo.html`
- Shared CSS: `docs/assets/style.css` (already exists — do not overwrite without reason)
- Manifest: `docs/.manifest.json` (if missing, treat as first run starting from an empty object)
- Optional progress note: `.omc/state/docs-html-progress.md` (advisory only; the manifest is the source of truth)

## Manifest schema

```json
{
  "version": 1,
  "last_sync_at": "ISO-8601",
  "files": {
    "<md_path_relative_to_repo>": {
      "sha256": "<hex>",
      "mtime": "ISO-8601",
      "html_path": "docs/<...>.html"
    }
  }
}
```

`sha256` is the SHA-256 of the source `.md` content. `mtime` is informational; the source of truth for change detection is **sha256**.

## In-scope paths

Only `.md` files matching one of these globs are tracked:

- `*.md` (repo root)
- `.claude/**/*.md`
- `go/**/*.md`
- `FS1/**/*.md`

Note: a `**` segment in glob syntax already matches any depth. `FS1/**/*.md` is correct; `FS1/**/**/*.md` is syntactically valid in most globbers but redundant — do not use it.

## Exclude paths (never synced)

These are applied **after** the include scan:

- `**/*.kr.md` — user-managed files. **Never read, write, or touch them** (global CLAUDE.md rule).
- `FS1/Library/**`, `FS1/Logs/**`, `FS1/Temp/**`, `FS1/obj/**`, `FS1/Builds/**`, `FS1/UserSettings/**` — Unity build/cache output.
- `FS1/Library/PackageCache/**` — explicit (covered by `FS1/Library/**`, listed here for clarity).
- `reference/old_uwo/**`, `reference/old_japchae/**` — legacy reference dumps.
- `node_modules/**`, `.git/**`.
- `graphify-out*/**` — generated knowledge-graph dumps.
- `.omc/**` — OMC state, plans, specs.
- `docs/**` — the output tree itself.

## Steps

### Step 1 — Read manifest
- Read `docs/.manifest.json`. If missing, start from `{ "version": 1, "files": {} }`.

### Step 2 — Scan current filesystem
- Use Glob with the in-scope patterns, then filter out anything matching an exclude pattern, then drop any `*.kr.md`.
- For each remaining file:
  - Compute SHA-256 of the content (PowerShell: `Get-FileHash -Algorithm SHA256`; Bash: `sha256sum`).
  - Record the file's UTC mtime in ISO-8601.

### Step 3 — Compute diff

| Bucket | Condition | Action |
|---|---|---|
| **new** | in scan, not in manifest | generate HTML |
| **changed** | in both, sha256 differs | regenerate HTML (overwrite) |
| **deleted** | in manifest, not in scan | confirm with user, then delete HTML |
| **unchanged** | in both, sha256 equal | skip |

### Step 4 — Apply changes

**For each new/changed file:**
1. Read the source `.md`.
2. Convert to a Korean-language HTML page following the "Conversion rules" section below.
3. Write to the target path (Write creates parent directories automatically).

**For deletions:**
1. Show the user the full list of HTML files that will be removed.
2. Ask once via `AskUserQuestion`.
3. On approval, delete each HTML file and remove the entry from the manifest.
4. If declined, leave the manifest entry in place and report it as "kept (no source)".

### Step 5 — Regenerate the index
- If at least one new / changed / deleted file was processed, regenerate `docs/index.html`.
- Group entries by top-level source folder: `.claude/`, `.claude/rules/`, `.claude/memory/`, `.claude/commands/`, `.claude/skills/`, `.claude/guide/`, `go/`, `FS1/`, root, and a `.claude/hookify.*.local.md` bucket (these are flat files directly under `.claude/`, not a subfolder — match by filename pattern, not by directory).
- For each entry: link + one-line Korean description.
- To keep one-line descriptions stable across runs, store them in the manifest as an optional `description` field per file; generate them once on first conversion and reuse on later index regenerations unless the file was re-converted.

### Step 6 — Save manifest
- Update every affected entry (sha256, mtime, html_path, optional description).
- Set `last_sync_at` to the current UTC time.
- Write `docs/.manifest.json` with 2-space indentation.
- Save incrementally if processing many files — after every N HTML writes, flush the manifest so a crash mid-run leaves usable state.

### Step 7 — Report
Show the user a concise summary:

```
docs-sync complete
  new      : N  (list)
  changed  : N  (list)
  deleted  : N  (list — removed after confirmation)
  unchanged: N
  index    : regenerated / unchanged
```

### Step 8 — Auto-loop until done

After reporting, decide whether to continue automatically:

- If this run **processed any files** (`new > 0` OR `changed > 0`) AND the previous scan reported more than what fit in this turn (i.e. the batch was capped for context budget), invoke the built-in `loop` skill so the next turn re-runs `/docs-sync` on a fresh context:

  ```
  Skill("loop", args="/docs-sync")
  ```

- If this run had `new = 0` AND `changed = 0` AND `deleted = 0` (everything already synced), do NOT invoke loop — exit cleanly with the final report.

- If a `deleted` confirmation was declined by the user, exit without looping (respect user intent).

This makes `/docs-sync` self-perpetuating: a single invocation drives every in-scope file to converted state, regardless of how many batches it takes. The user never has to re-type `/docs-sync` for unfinished work.

Single-shot mode (`--once`): if `{{ARGUMENTS}}` contains `--once`, skip the loop invocation in Step 8 even when work remains. Use this for diagnostic runs.

## Conversion rules (the style established in this project)

### HTML page template

```html
<!DOCTYPE html>
<html lang="ko">
<head>
<meta charset="UTF-8">
<title>{slug} — {short Korean subtitle}</title>
<link rel="stylesheet" href="{relative-path}/assets/style.css">
<script src="https://cdn.jsdelivr.net/npm/mermaid/dist/mermaid.min.js"></script>
<script>mermaid.initialize({startOnLoad:true,theme:'dark',themeVariables:{darkMode:true,background:'#161b22',primaryColor:'#1c2330',primaryTextColor:'#c9d1d9',primaryBorderColor:'#30363d',lineColor:'#58a6ff'}});</script>
</head>
<body>
<div class="layout">
<header class="page-header">
  <div class="breadcrumb"><a href="{relative-path}/index.html">📚 문서 홈</a> / {path segments} / <strong>{filename}.md</strong></div>
  <h1>{emoji} {Korean title}</h1>
  <p>{one-line Korean description}. <span class="badge ...">...</span></p>
</header>

<section class="summary-card">
  <h2>요약</h2>
  <p>{2-3 sentence Korean summary}</p>
  <h3>핵심 포인트</h3>
  <ul class="key-points">
    <li>...</li>
  </ul>
</section>

{body: Korean translation + visualization}

<footer class="page-footer"><p>원본: <code>{md_path}</code></p></footer>
</div>
</body>
</html>
```

`{relative-path}` is the relative path from the output HTML file up to `docs/`. Examples:
- `docs/.claude/rules/X.html` → `../..`
- `docs/go/MYSQL.html` → `..`
- `docs/FS1/Assets/Localization/WORKFLOW.html` → `../../..`

### Body authoring rules

- Translate prose to Korean. Keep file paths, code identifiers, package names, function names, CLI commands, and SQL **as-is in the original**.
- Use `<table>` aggressively for any "field/description" or "option/meaning" content.
- Use **mermaid diagrams** for system architecture, dataflow, dependency layering, state machines, decision flows. Short README-style docs can skip mermaid.
- Use `<div class="callout warn|danger|info|tip|success">` for important warnings, prohibitions, and tips. Include a `<div class="callout-title">` line.
- Preserve code blocks as `<pre><code>...</code></pre>`. Remember to HTML-escape `<`, `>`, `&` inside code.
- **Do not change the original document's facts.** Expand explanations only — never invent constraints or omit existing ones.
- Always end with the footer linking to the original source path.

### Available CSS classes

- `.summary-card` (the summary + key-points block at the top)
- `.callout.info | .warn | .danger | .success | .tip` (use with a `.callout-title`)
- `.badge.client | .server | .rule | .warn | .danger` (a bare `.badge` is also fine)
- `.mermaid` (applied automatically to mermaid containers)
- Tables, code blocks, headings, and links are styled by `style.css` for dark mode.

### Length guidance

- **Large source** (>200 lines): full Korean translation with depth, 1-3 diagrams.
- **Medium source**: distilled translation, 0-1 diagrams.
- **Short source** (<50 lines): summary card + concise body. Do not force a diagram.

### TODO.md rendering contract

Applies specifically to converting `.claude/memory/TODO.md` → `docs/.claude/memory/TODO.html`.

TODO.md is structured around trigger conditions (when each item must be done), not topics. The HTML must make the **trigger axis** visually dominant; the topic axis comes second.

1. **Top of the page — trigger legend card**: render TODO.md's "Section legend" table inside a `.summary-card`, and inside it use three coloured badges that match the corresponding section headings:
   - `<span class="badge">During development</span>` — neutral / info colour.
   - `<span class="badge danger">Before live launch</span>` — red / warn colour, this is the launch-gating bucket.
   - `<span class="badge warn">Before implementing X</span>` — yellow / conditional, fires only on a trigger.
2. **Section heading badges**: prepend each of the three top-level section headings (`During development`, `Before live launch`, `Before implementing X`) with the matching badge so the trigger class is obvious without reading the section title.
3. **Sub-section grouping inside "Before live launch"**: the launch bucket contains several distinct capability areas (gatewayd S3, font policy, server scalability, network security). Each MUST be rendered as a separate visual card (`.callout` block or table-grouped section) so a reader can spot the "is my area done?" answer at a glance. Do not collapse them into one wall of bullet points.
4. **Trigger callouts under "Before implementing X"**: every `Trigger:` line must be wrapped in a `<div class="callout info">` (or similar) with a bold `<div class="callout-title">Trigger</div>` so the dependency relationship is visually pulled out of the body text.
5. **Checklists**: keep the `- [ ]` bullets as HTML checkbox lists (disabled `<input type="checkbox" disabled>`), so the "what remains" feel survives the format conversion.
6. **No table-of-contents anchors invented**: only anchors that exist in the TODO.md source (the three section headings + the legend) need to be linkable. Do not invent fake anchor IDs for sub-sections — they will rot.
7. **Mermaid timeline / flowchart (optional, only if it adds value)**: a small mermaid timeline showing `now → during-development → before-live-launch → live` may be added at the top, but only if it materially clarifies the trigger ordering. Skip if it would just restate the section legend.

Additional hard rule for this file specifically: do not add or remove items during conversion — every bullet in TODO.md must appear in the HTML, and nothing extra.

## SHA-256 computation

PowerShell:
```powershell
(Get-FileHash -Algorithm SHA256 -Path "<md_path>").Hash.ToLower()
```

Bash:
```bash
sha256sum "<md_path>" | awk '{print $1}'
```

## PowerShell 5.1 pitfalls (observed during real runs)

These bugs were hit during actual /docs-sync execution. Avoid them when writing the orchestration script.

### Relative-path computation

Do NOT use `(Resolve-Path -Relative).TrimStart('.\')`. `TrimStart` takes a **character set**, not a string — `.` and `\` are both stripped, so `.\.claude\CLAUDE.md` becomes `claude\CLAUDE.md` and dot-prefixed directories like `.claude/` get wrongly excluded by the include filter.

Use explicit substring instead:

```powershell
$repoRoot = (Get-Location).Path
$rel = $f.FullName.Substring($repoRoot.Length + 1).Replace('\','/')
```

### `Get-ChildItem` on dot-prefixed directories

`Get-ChildItem -Recurse` does not descend into hidden-attributed directories by default. On Windows, `.claude/` may or may not be hidden depending on how it was created — pass `-Force` to be safe:

```powershell
Get-ChildItem -Path . -Filter *.md -Recurse -File -Force
```

### `ConvertFrom-Json -AsHashtable` is unavailable

PowerShell 5.1 (Windows PowerShell) does NOT support the `-AsHashtable` flag. `ConvertFrom-Json` always returns a `PSCustomObject`. Indexing it like a hashtable (`$json.files[$key]`) silently returns null.

Convert explicitly when you need to mutate entries by key:

```powershell
$json = Get-Content 'docs/.manifest.json' -Raw | ConvertFrom-Json
$files = @{}
foreach ($p in $json.files.PSObject.Properties) {
  $files[$p.Name] = @{
    sha256    = $p.Value.sha256
    mtime     = $p.Value.mtime
    html_path = $p.Value.html_path
  }
}
# Mutate $files as a hashtable, then write back:
$wrap = @{ version = 1; last_sync_at = (Get-Date).ToUniversalTime().ToString('o'); files = $files }
$wrap | ConvertTo-Json -Depth 5 | Set-Content 'docs/.manifest.json' -Encoding UTF8
```

### Output encoding

`Set-Content` / `Out-File` default to UTF-16 LE (with BOM) on PowerShell 5.1. Always pass `-Encoding UTF8` when writing the manifest or any file that another tool (or Read) will consume.

## First-run handling

If the manifest is missing or empty, every in-scope `.md` is reported as "new" and the bulk conversion may be large. Confirm once with the user:

> The manifest is empty. Treat this as a first run and convert N files?

On approval, proceed. Save the manifest incrementally so a partial run leaves a usable state for the next invocation.

## Hard prohibitions

- Never read, write, or delete any `*.kr.md` file.
- Never create files outside `docs/` (manifest and HTML outputs both live under `docs/`).
- Never modify the source `.md` files.
- Never regenerate an unchanged file (sha256 match = skip).
- Never add a `.kr.md` entry to the manifest.
- Do not ask the user whether to gitignore `docs/.manifest.json` — leave that decision to them.

## Edge cases

- **HTML conversion error for one file**: skip that file, include it in the report under "errors", do not update its manifest entry — it will be retried next run.
- **Manifest parse failure**: rename to `docs/.manifest.json.bak` and start from an empty manifest (effectively a full reconvert). Warn the user.
- **Non-UTF-8 source**: assume UTF-8. If reading fails, report and skip.
- **Source mtime unreadable** (rare): still hash the content; record mtime as the current time as a fallback.
