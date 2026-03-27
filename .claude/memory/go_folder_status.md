---
name: go 폴더 정리 현황
description: go/ 하위 폴더별 작업 상태 — 수정 완료 vs 정리 필요, lobbyd 컴파일 상태
type: project
---

go/ 폴더는 이전 프로젝트(japchae)에서 파일을 가져온 것들이 섞여 있음.
go.mod 모듈명은 `japchae`→`fs1`로 변경 완료.

**수정 완료 (FS1 프로젝트에 맞게 작업됨):**
- `cms/` — 기획 데이터
- `cmstool/` — CMS 관련 도구
- `codegen/` — 코드 생성
- `proto/` — 프로토콜 정의
- `runner/` — 실행기

**lobbyd 컴파일 상태: 성공 (2026-03-27)**
- 이전 프로젝트 CMS/Proto 타입을 참조하는 코드 ~200개 파일을 `/* */` 블록 주석 처리
- 주석 처리 대상: genv/, wdb/, route/, world/, social/, session/, wredis/, aid/, prom/, gm/, hack/ 등
- lobbyd.go에서 주석 처리된 패키지의 import 및 호출도 주석 처리
- 주석 처리 파일에는 `// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.` 마커가 있음
- 구조 문서: `go/ADAPTED_FOLDERS.md`

**정리 필요 (이전 프로젝트 코드, 하나씩 정리 예정):**
- `botm/`, `botv/`, `common/`, `config/`, `etcd/`, `excel/`, `jcvm/`, `log/`, `metrics/`, `mig/`, `pushd/`, `rif/`, `serr/`

**Why:** 게임이 다르므로 기획 데이터(cms) 등이 달라서 컴파일 에러 발생. 코드를 삭제하지 않고 주석 처리하여 차후 참고용으로 보존.

**How to apply:** 새 기능 구현 시 주석 처리된 코드를 참고하여 복원/재작성. `// FS1:` 마커로 검색 가능.
