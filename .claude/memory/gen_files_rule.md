---
name: _gen 파일 수정 금지 규칙
description: *_gen.go 등 자동 생성 파일은 직접 수정 금지 — codegen이 덮어쓰므로 수동 수정 무의미
type: feedback
---

`*_gen.go` 파일(cms_gen.go, cmstype_gen.go, const_gen.go, enum_gen.go, id_gen.go, *_gen.go in proto/) 등 자동 생성 파일은 절대 직접 수정하지 말 것.

**Why:** codegen 도구가 스키마에서 자동 생성하는 파일이므로, 직접 수정해도 다음 codegen 실행 시 덮어씌워짐.

**How to apply:** 컴파일 에러가 _gen 파일에서 발생하면, _gen 파일을 고치지 말고 해당 파일을 참조하는 쪽 코드를 수정(주석 처리 등)할 것. 스키마 변경이 필요하면 codegen/schema/ YAML을 수정 후 codegen 재실행.
