---
name: Codegen Pipeline
description: Go codegen structure — Schema YAML → Go templates → C#/Go auto-generation pipeline details
type: project
---

# Codegen Pipeline (go/codegen/)

## Data Flow

```
YAML Schema (go/codegen/schema/)     Excel (Design Data)
  ├─ enum.yaml                            │
  ├─ id.yaml                              │
  ├─ const.yaml ←─────── read values ─────┘
  └─ cms_type.yaml
         │
         ▼
  schema.Init() → FAllSchema
         │
         ├─ cmspro.Golang()  → go/cms/*_gen.go
         └─ cmspro.Unity()   → FS1/Assets/Scripts/Cms/*.cs
```

## Core Schema Types (go/codegen/schema/schema.go)

| Type | Description | Key Fields |
|------|-------------|------------|
| `FAllSchema` | Full schema container | `.CmsStructs`, `.EnumList`, `.ConstList`, `.IdList` |
| `FCmsStructSchema` | Single CMS table | `.GetName()`, `.GetIdName()`, `.GetCSharpIdType()`, `.Fields`, `.HasFK()` |
| `FCmsFieldSchema` | Single table field | `.Name`, `.CSharpType`, `.IsFK()`, `.IsFR()`, `.IsSequence()`, `.CodeOnly` |
| `FEnumSchema` | Enumeration | `.Name`, `.Elems`, `.GenInvalid` |
| `FConstSchema` | Constant group | `.Name`, `.CSharpType`, `.CSharpLiteralSuffix`, `.Elems` |
| `FIdSchema` | Entity ID type | `.Name`, `.CSharpType`, `.Arithmetic` |

## Client/Server Filtering

- `schema.GetSchemaForClient()` — Fields with Export="client" or "all" only
- `schema.GetSchemaForServer()` — Fields with Export="server" or "all" only
- `schema.GetAll()` — No filter, all fields

## Unity C# Generation (go/codegen/cmspro/unity.go)

### Generation Flow

```go
func Unity() error {
    tmpl := template.New("master").Funcs(funcMap)

    // Files receiving full schema
    runUnityTemplate(tmpl, "cms_gen_cs.tmpl", "Cms.cs", schema.GetSchemaForClient())
    runUnityTemplate(tmpl, "cmstype_gen_cs.tmpl", "CmsType.cs", ...)
    runUnityTemplate(tmpl, "const_gen_cs.tmpl", "Const.cs", ...)
    runUnityTemplate(tmpl, "id_gen_cs.tmpl", "Id.cs", ...)
    runUnityTemplate(tmpl, "enum_gen_cs.tmpl", "Enum.cs", ...)
    runUnityTemplate(tmpl, "cms_provider_gen_cs.tmpl", "CmsProvider.cs", ...)

    // Files receiving individual structs
    for _, structInfo := range schema.GetAll().CmsStructs {
        runUnityTemplate(tmpl, "cms_table_gen_cs.tmpl",
            "Cms" + structInfo.GetName() + "Table.cs", structInfo)
    }
}
```

### 3 Execution Functions

| Function | Output Path | data |
|----------|-------------|------|
| `runUnityTemplate()` | `gUnityDestPath/` | Directly specified |
| `runUnityTableTemplate()` | `gUnityDestPath/` | `*FCmsStructSchema` |
| `runUnityEditorTemplate()` | `../unity_for_runner_test/Assets/Scripts/Editor/Cms/` | `GetSchemaForClient()` (fixed) |

### Template Functions (funcMap)

| Function | Purpose | Example |
|----------|---------|---------|
| `upper` | PascalCase | `item` → `Item` |
| `camel` | camelCase | `item` → `item` |
| `snake` | SCREAMING_SNAKE | `item` → `ITEM` |
| `parseFunc` | C# parse function name | `int` → `ParseInt`, `EItemType` → `ParseEnum<EItemType>` |
| `add` | Integer addition | `add 1 2` → `3` |

## Template → Output Mapping

| Template | Output | data | Content |
|----------|--------|------|---------|
| `cms_gen_cs.tmpl` | `Cms.cs` | Full | Row classes + CmsManager |
| `cmstype_gen_cs.tmpl` | `CmsType.cs` | Full | Type-safe ID (ItemNo, etc.) |
| `cms_table_gen_cs.tmpl` | `Cms*Table.cs` | Per struct | ScriptableObject table |
| `const_gen_cs.tmpl` | `Const.cs` | Full | Constants |
| `id_gen_cs.tmpl` | `Id.cs` | Full | Entity ID (AccountId, etc.) |
| `enum_gen_cs.tmpl` | `Enum.cs` | Full | Enum + Extensions |
| `cms_provider_gen_cs.tmpl` | `CmsProvider.cs` | Full | ICmsProvider + CmsProvider (DI wrapper) |
| `cms_importer_gen_cs_complete.tmpl` | Editor | Full | CSV→ScriptableObject importer |

## How to Add New Generated Files

1. Create `.tmpl` file in `go/codegen/cmspro/`
2. Add `runUnityTemplate()` call in `Unity()` function of `unity.go`
3. Verify with `go build ./...`

## Template Writing Rules

- Go `text/template` syntax (not Jinja2)
- Iterate tables with `{{range $name, $info := .CmsStructs}}`
- Skip `IsFR`, `CodeOnly` when iterating Row fields
- Type-safe ID name: `{{upper (printf "%s_%s" $name $info.GetIdName)}}`
- Use `.CSharpType` for C# types (not `.Type`)
- Output is automatically normalized to CRLF

## Config Paths (config.yaml)

- `cms.golangDestPath` — Go generation output path
- `cms.unityDestPath` — Unity generation output path
- `cms.sourcePath` — Excel source path
- `cms.serverPath` / `cms.clientPath` — CSV output path
