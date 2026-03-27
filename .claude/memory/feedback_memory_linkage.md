---
name: 메모리/문서 파일 생성 시 연결점 필수
description: 새 메모리 파일이나 참고 문서 생성 시 MEMORY.md 또는 관련 메모리에서 찾을 수 있도록 연결점을 반드시 만들 것
type: feedback
---

새 파일(메모리, 문서, 참고자료)을 생성하면 MEMORY.md 인덱스 또는 관련 메모리 파일에서 해당 파일을 찾을 수 있는 연결점을 반드시 만들 것.

**Why:** `go/ADAPTED_FOLDERS.md`를 생성했지만 MEMORY.md에서 연결이 없어 다음 세션에서 존재를 알 수 없었음.

**How to apply:**
- `.claude/memory/` 내 메모리 파일 → MEMORY.md에 직접 링크 추가
- 프로젝트 내 참고 문서 (예: `go/ADAPTED_FOLDERS.md`) → 관련 메모리 파일(예: `go_folder_status.md`)에 경로를 명시하거나, MEMORY.md 인덱스에 추가
- 연결점 없는 고아 파일이 되지 않도록 생성 직후 확인
