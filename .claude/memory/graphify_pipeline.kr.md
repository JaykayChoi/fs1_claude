# Graphify 파이프라인 — FS1 프로젝트

이 프로젝트는 두 개의 지식 그래프를 유지합니다.

## 대상

| 키워드 | 입력 | 출력 폴더 |
|--------|------|-----------|
| "클라 그래프" | `FS1/Assets/Scripts` | `graphify-out_unity/` |
| "서버 그래프" | `go/lobbyd` + `go/cms` + `go/common` + `go/proto` | `graphify-out_lobbyd/` |
| "둘 다" | 위 두 가지 | 둘 다 — 순차 실행 (CWD에 임시 파일 공유) |

각 파이프라인 완료 후: `mv graphify-out graphify-out_unity` (또는 `_lobbyd`)

---

## lobbyd 감지 — 커스텀 병합 (4개 디렉토리)

`detect(Path('go'))`는 원치 않는 디렉토리를 포함하므로, 4개를 각각 병합해야 함 (graphify_pipeline.md 참조)

---

## 알려진 주의사항

| 문제 | 해결 |
|------|------|
| 셸이 bash (PowerShell 아님) | `mkdir -p` 사용, `New-Item` 불가 |
| lobbyd 캐시가 `go/lobbyd/session` (디렉토리)에서 충돌 | lobbyd는 `save_semantic_cache()` 건너뜀 |
| Python 파일 읽기 시 cp949 오류 | `encoding='utf-8'` 또는 `errors='replace'` 항상 사용 |
| `to_html()` `source_file=None`에서 충돌 | 패치 필요 (graphify_pipeline.md 참조) |
| lobbyd > 200개 파일 경고 | 사용자가 이미 4개 디렉토리로 사전 필터링 — 묻지 말고 진행 |

---

## 증분 업데이트 (--update)

`detect_incremental`은 실제로 존재하며 `manifest_path` 파라미터로 우리 폴더 구조에서 작동합니다.

**Unity:**
```python
from graphify.detect import detect_incremental
from pathlib import Path
result = detect_incremental(Path('FS1/Assets/Scripts'), manifest_path='graphify-out_unity/manifest.json')
```

**lobbyd:** 4개 디렉토리 각각에 `detect_incremental`을 실행하고 `new_files`를 병합. full detect 병합과 동일한 패턴. `manifest_path='graphify-out_lobbyd/manifest.json'` 사용.

**update vs 전체 재생성 판단 기준:**
- `--update`: 일부 파일만 변경된 경우 (일반 개발). 변경 파일만 재추출 → 훨씬 빠르고 저렴.
- 전체 재생성: 아키텍처가 크게 바뀌었거나 최초 설치 시.

---

참고: 이 파일은 사용자 참조용입니다. Claude는 `.kr.md` 파일을 읽지 않습니다.
