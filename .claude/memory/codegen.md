---
name: Codegen 파이프라인
description: Go codegen 구조 — 스키마 YAML → Go 템플릿 → C#/Go 자동생성 파이프라인 상세
type: project
---

# Codegen 파이프라인 (go/codegen/)

## 데이터 흐름

```
YAML 스키마 (go/codegen/schema/)     Excel (기획 데이터)
  ├─ enum.yaml                            │
  ├─ id.yaml                              │
  ├─ const.yaml ←─────── 값 읽기 ─────────┘
  └─ cms_type.yaml
         │
         ▼
  schema.Init() → FAllSchema
         │
         ├─ cmspro.Golang()  → go/cms/*_gen.go
         └─ cmspro.Unity()   → FS1/Assets/Scripts/Cms/*.cs
```

## 핵심 스키마 타입 (go/codegen/schema/schema.go)

| 타입 | 설명 | 주요 필드 |
|------|------|-----------|
| `FAllSchema` | 전체 스키마 컨테이너 | `.CmsStructs`, `.EnumList`, `.ConstList`, `.IdList` |
| `FCmsStructSchema` | CMS 테이블 하나 | `.GetName()`, `.GetIdName()`, `.GetCSharpIdType()`, `.Fields`, `.HasFK()` |
| `FCmsFieldSchema` | 테이블 필드 하나 | `.Name`, `.CSharpType`, `.IsFK()`, `.IsFR()`, `.IsSequence()`, `.CodeOnly` |
| `FEnumSchema` | 열거형 | `.Name`, `.Elems`, `.GenInvalid` |
| `FConstSchema` | 상수 그룹 | `.Name`, `.CSharpType`, `.CSharpLiteralSuffix`, `.Elems` |
| `FIdSchema` | Entity ID 타입 | `.Name`, `.CSharpType`, `.Arithmetic` |

## 클라이언트/서버 필터링

- `schema.GetSchemaForClient()` — Export="client" 또는 "all"인 필드만
- `schema.GetSchemaForServer()` — Export="server" 또는 "all"인 필드만
- `schema.GetAll()` — 필터 없이 전체

## Unity C# 생성 (go/codegen/cmspro/unity.go)

### 생성 흐름

```go
func Unity() error {
    tmpl := template.New("master").Funcs(funcMap)

    // 전체 스키마 전달하는 파일들
    runUnityTemplate(tmpl, "cms_gen_cs.tmpl", "Cms.cs", schema.GetSchemaForClient())
    runUnityTemplate(tmpl, "cmstype_gen_cs.tmpl", "CmsType.cs", ...)
    runUnityTemplate(tmpl, "const_gen_cs.tmpl", "Const.cs", ...)
    runUnityTemplate(tmpl, "id_gen_cs.tmpl", "Id.cs", ...)
    runUnityTemplate(tmpl, "enum_gen_cs.tmpl", "Enum.cs", ...)
    runUnityTemplate(tmpl, "cms_provider_gen_cs.tmpl", "CmsProvider.cs", ...)

    // 개별 struct 전달하는 파일들
    for _, structInfo := range schema.GetAll().CmsStructs {
        runUnityTemplate(tmpl, "cms_table_gen_cs.tmpl",
            "Cms" + structInfo.GetName() + "Table.cs", structInfo)
    }
}
```

### 실행 함수 3종

| 함수 | 출력 경로 | data |
|------|-----------|------|
| `runUnityTemplate()` | `gUnityDestPath/` | 직접 지정 |
| `runUnityTableTemplate()` | `gUnityDestPath/` | `*FCmsStructSchema` |
| `runUnityEditorTemplate()` | `../unity_for_runner_test/Assets/Scripts/Editor/Cms/` | `GetSchemaForClient()` (고정) |

### 템플릿 함수 (funcMap)

| 함수 | 역할 | 예시 |
|------|------|------|
| `upper` | PascalCase | `item` → `Item` |
| `camel` | camelCase | `item` → `item` |
| `snake` | SCREAMING_SNAKE | `item` → `ITEM` |
| `parseFunc` | C# 파싱 함수명 | `int` → `ParseInt`, `EItemType` → `ParseEnum<EItemType>` |
| `add` | 정수 덧셈 | `add 1 2` → `3` |

## 템플릿 → 출력 매핑

| 템플릿 | 출력 | data | 내용 |
|--------|------|------|------|
| `cms_gen_cs.tmpl` | `Cms.cs` | 전체 | Row 클래스 + CmsManager |
| `cmstype_gen_cs.tmpl` | `CmsType.cs` | 전체 | Type-safe ID (ItemNo 등) |
| `cms_table_gen_cs.tmpl` | `Cms*Table.cs` | 개별 struct | ScriptableObject 테이블 |
| `const_gen_cs.tmpl` | `Const.cs` | 전체 | 상수 |
| `id_gen_cs.tmpl` | `Id.cs` | 전체 | Entity ID (AccountId 등) |
| `enum_gen_cs.tmpl` | `Enum.cs` | 전체 | Enum + Extensions |
| `cms_provider_gen_cs.tmpl` | `CmsProvider.cs` | 전체 | ICmsProvider + CmsProvider (DI 래퍼) |
| `cms_importer_gen_cs_complete.tmpl` | Editor | 전체 | CSV→ScriptableObject 임포터 |

## 새 생성 파일 추가 방법

1. `go/codegen/cmspro/` 에 `.tmpl` 파일 생성
2. `unity.go`의 `Unity()` 함수에 `runUnityTemplate()` 호출 추가
3. `go build ./...` 로 검증

## 템플릿 작성 규칙

- Go `text/template` 문법 (Jinja2 아님)
- `{{range $name, $info := .CmsStructs}}` 로 테이블 반복
- Row 필드 반복 시 `IsFR`, `CodeOnly` 건너뛰기
- Type-safe ID 이름: `{{upper (printf "%s_%s" $name $info.GetIdName)}}`
- C# 타입은 `.CSharpType` 사용 (`.Type` 아님)
- 출력은 자동으로 CRLF 정규화됨

## 설정 경로 (config.yaml)

- `cms.golangDestPath` — Go 생성 출력 경로
- `cms.unityDestPath` — Unity 생성 출력 경로
- `cms.sourcePath` — Excel 소스 경로
- `cms.serverPath` / `cms.clientPath` — CSV 출력 경로
