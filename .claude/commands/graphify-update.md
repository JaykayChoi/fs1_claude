Update the FS1 knowledge graph(s) using graphify. Accepts an argument: `클라`, `서버`, or `둘다`.

## Targets

| Arg | Input dirs | Output folder |
|-----|-----------|---------------|
| `클라` | `FS1/Assets/Scripts` | `graphify-out_unity/` |
| `서버` | `go/lobbyd`, `go/cms`, `go/common`, `go/proto` | `graphify-out_lobbyd/` |
| `둘다` | Both | Both — run sequentially (shared temp files in CWD) |

After each pipeline: rename `graphify-out` → `graphify-out_unity` or `graphify-out_lobbyd`.

If no argument is given, ask the user which target.

---

## Unity Update (`클라`)

```python
from graphify.detect import detect_incremental
from pathlib import Path
result = detect_incremental(Path('FS1/Assets/Scripts'), manifest_path='graphify-out_unity/manifest.json')
```

Use `detect` (full rebuild) if manifest doesn't exist or user requested full rebuild.

---

## lobbyd Update (`서버`)

Standard `detect` includes unwanted dirs — must merge 4 dirs separately:

```python
from graphify.detect import detect, detect_incremental
from pathlib import Path

dirs = ['go/lobbyd', 'go/cms', 'go/common', 'go/proto']
merged = {'total_files': 0, 'total_words': 0, 'files': {}, 'skipped_sensitive': [], 'needs_graph': True, 'warning': None}
for d in dirs:
    r = detect_incremental(Path(d), manifest_path='graphify-out_lobbyd/manifest.json')
    merged['total_files'] += r.get('total_files', 0)
    merged['total_words'] += r.get('total_words', 0)
    for ftype, flist in r.get('files', {}).items():
        merged['files'].setdefault(ftype, [])
        merged['files'][ftype].extend(flist)
    merged['skipped_sensitive'].extend(r.get('skipped_sensitive', []))
```

Use `detect` instead of `detect_incremental` for full rebuild.

---

## When to use `--update` vs full rebuild

- **Incremental (`--update`)**: Only a few files changed (normal development). Much faster.
- **Full rebuild**: Architecture significantly restructured, or first-time setup.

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

## Subagent Rules

- Write JSON to absolute path: `C:/work/fs1_claude/.graphify_chunk_N.json`
- Use the Write tool (not just return JSON in response)
- Prompt must include "Write the result JSON to `C:/work/fs1_claude/.graphify_chunk_N.json`"

---

## Scale Reference

| | Unity | lobbyd |
|-|-------|--------|
| Files | 83 | 288 |
| Chunks (22/ea) | 4 | 14 |
| AST nodes | ~2044 | ~3068 |
| Final nodes | ~2083 | ~3972 |
| Communities | 238 | 452 |
