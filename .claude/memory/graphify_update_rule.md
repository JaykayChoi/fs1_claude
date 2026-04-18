# Graphify Update Rule — FS1 Project

How to (re)build the two knowledge graphs for this project.

> **When to QUERY `GRAPH_REPORT.md`** (decision checklist for consulting the graph during normal sessions) lives in the root `CLAUDE.md` → "Knowledge Graphs (graphify)" section.
> This file covers only **how to rebuild / update** the graph, which is only needed when the user explicitly asks to update.

## Targets

| Keyword | Input | Output folder |
|---------|-------|---------------|
| "클라 그래프" | `FS1/Assets/Scripts` | `graphify-out_unity/` |
| "서버 그래프" | `go/lobbyd` + `go/cms` + `go/common` + `go/proto` | `graphify-out_lobbyd/` |
| "둘 다" | Both above | Both — run sequentially (shared temp files in CWD) |

After each pipeline: `mv graphify-out graphify-out_unity` (or `_lobbyd`).

---

## lobbyd Detect — Custom Merge (4 dirs)

Standard `detect(Path('go'))` includes unwanted dirs. Must merge 4 separately:

```python
from graphify.detect import detect
from pathlib import Path
dirs = ['go/lobbyd', 'go/cms', 'go/common', 'go/proto']
merged = {'total_files': 0, 'total_words': 0, 'files': {}, 'skipped_sensitive': [], 'needs_graph': True, 'warning': None}
for d in dirs:
    r = detect(Path(d))
    merged['total_files'] += r.get('total_files', 0)
    merged['total_words'] += r.get('total_words', 0)
    for ftype, flist in r.get('files', {}).items():
        merged['files'].setdefault(ftype, [])
        merged['files'][ftype].extend(flist)
    merged['skipped_sensitive'].extend(r.get('skipped_sensitive', []))
```

---

## Known Pitfalls

| Issue | Fix |
|-------|-----|
| Shell is bash, not PowerShell | Use `mkdir -p`, not `New-Item` |
| lobbyd cache crashes on `go/lobbyd/session` (directory) | Skip `save_semantic_cache()` for lobbyd entirely |
| Python file reads produce cp949 errors | Always use `encoding='utf-8'` or `errors='replace'` |
| `to_html()` crashes on `source_file=None` | Patch: `for n in nodes: if not n.get('source_file'): n['source_file'] = ''` |
| lobbyd > 200 files warning | User pre-filtered to 4 dirs — proceed without asking |

---

## Scale Reference

| | Unity | lobbyd |
|-|-------|--------|
| Files | 83 | 288 |
| Chunks (22/ea) | 4 | 14 |
| AST nodes | ~2044 | ~3068 |
| Final nodes | ~2083 | ~3972 |
| Communities | 238 | 452 |

---

## Subagent Prompt Rules

- Write JSON to absolute path: `C:/work/fs1_claude/.graphify_chunk_N.json`
- Use the Write tool (not just return JSON in response)
- Prompt must include "Write the result JSON to `C:/work/fs1_claude/.graphify_chunk_N.json`"

---

## Incremental Update (--update)

`detect_incremental` exists and works with our folder structure via `manifest_path` param.

**Unity:**
```python
from graphify.detect import detect_incremental
from pathlib import Path
result = detect_incremental(Path('FS1/Assets/Scripts'), manifest_path='graphify-out_unity/manifest.json')
```

**lobbyd:** Run `detect_incremental` on each of the 4 dirs separately and merge `new_files`, same pattern as full detect merge above. Use `manifest_path='graphify-out_lobbyd/manifest.json'` for each.

**When to use update vs full rebuild:**
- `--update`: Only a few files changed (normal development). Only changed files re-extracted → 1 subagent per ~22 changed files. Much faster and cheaper.
- Full rebuild: Architecture significantly restructured, or first time setup.
