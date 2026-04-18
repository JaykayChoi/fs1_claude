# Graphify Update Rule — FS1 프로젝트

프로젝트의 두 지식 그래프를 (재)빌드하는 방법.

> **`GRAPH_REPORT.md` 를 언제 조회하는가** (일반 세션에서 그래프를 참조하기 위한 결정 체크리스트) 는 루트 `CLAUDE.md` → "Knowledge Graphs (graphify)" 섹션에 있음.
> 이 파일은 **그래프를 어떻게 재빌드/업데이트할지** 만 다룸. 사용자가 명시적으로 업데이트를 요청할 때만 필요.

## Targets

| 키워드 | 입력 | 출력 폴더 |
|---------|-------|---------------|
| "클라 그래프" | `FS1/Assets/Scripts` | `graphify-out_unity/` |
| "서버 그래프" | `go/lobbyd` + `go/cms` + `go/common` + `go/proto` | `graphify-out_lobbyd/` |
| "둘 다" | 위 둘 다 | 둘 다 — 순차 실행 (CWD 의 임시 파일 공유) |

각 파이프라인 후: `mv graphify-out graphify-out_unity` (또는 `_lobbyd`).

---

## lobbyd Detect — Custom Merge (4 개 디렉토리)

표준 `detect(Path('go'))` 는 원치 않는 dir 포함. 4 개를 개별 merge 해야 함:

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

| 이슈 | 해결 |
|-------|-----|
| 쉘은 bash, PowerShell 아님 | `mkdir -p` 사용, `New-Item` 금지 |
| lobbyd cache 가 `go/lobbyd/session` (디렉토리) 에서 크래시 | lobbyd 는 `save_semantic_cache()` 건너뛰기 |
| Python 파일 읽기 cp949 에러 | 항상 `encoding='utf-8'` 또는 `errors='replace'` 사용 |
| `to_html()` 이 `source_file=None` 에서 크래시 | 패치: `for n in nodes: if not n.get('source_file'): n['source_file'] = ''` |
| lobbyd > 200 files 경고 | 사용자가 4 개 dir 로 pre-filter 함 — 질문 없이 진행 |

---

## Scale Reference

| | Unity | lobbyd |
|-|-------|--------|
| 파일 수 | 83 | 288 |
| Chunks (22/ea) | 4 | 14 |
| AST 노드 | ~2044 | ~3068 |
| 최종 노드 | ~2083 | ~3972 |
| 커뮤니티 | 238 | 452 |

---

## Subagent Prompt Rules

- JSON 을 절대 경로로 Write: `C:/work/fs1_claude/.graphify_chunk_N.json`
- Write 도구 사용 (응답에서 JSON 반환만 X)
- 프롬프트에 "Write the result JSON to `C:/work/fs1_claude/.graphify_chunk_N.json`" 포함

---

## Incremental Update (--update)

`detect_incremental` 이 우리 폴더 구조에서 `manifest_path` 파라미터로 작동함.

**Unity:**
```python
from graphify.detect import detect_incremental
from pathlib import Path
result = detect_incremental(Path('FS1/Assets/Scripts'), manifest_path='graphify-out_unity/manifest.json')
```

**lobbyd:** 4 개 dir 각각에 `detect_incremental` 실행, `new_files` 를 merge. 전체 detect merge 와 동일 패턴. 각 호출에 `manifest_path='graphify-out_lobbyd/manifest.json'` 사용.

**언제 update vs 전체 재빌드:**
- `--update`: 소수 파일만 변경 (일반 개발). 변경 파일만 재추출 → 변경 파일 ~22 개당 서브에이전트 1 개. 훨씬 빠르고 저렴.
- 전체 재빌드: 아키텍처가 크게 재구조화, 또는 최초 설정.
