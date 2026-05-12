---
name: Codegen Pipeline
description: Go codegen structure — Schema YAML → Go templates → C#/Go auto-generation pipeline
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
                              FS1/Assets/Scripts/Cms/Tables/*.asset (Unity batch-mode importer)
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

    // Per-table files
    for _, structInfo := range schema.GetAll().CmsStructs {
        runUnityTemplate(tmpl, "cms_table_gen_cs.tmpl",
            "Cms" + structInfo.GetName() + "Table.cs", structInfo)
    }

    // Editor scripts (in Assets/Scripts/Editor/Cms/)
    runUnityEditorTemplate(tmpl, "cms_importer_gen_cs_complete.tmpl", "CmsScriptableObjectImporter.cs")
    runUnityEditorTemplate(tmpl, "cms_batchmode_verifier_gen_cs.tmpl", "CmsBatchModeVerifier.cs")
    runUnityEditorTemplate(tmpl, "cms_batchmode_testrunner_gen_cs.tmpl", "CmsBatchModeTestRunner.cs")
    runUnityEditorTemplate(tmpl, "cms_importer_test_gen_cs.tmpl", "CmsScriptableObjectImporterTest.cs")
    runUnityEditorTemplate(tmpl, "cms_test_asset_loading_gen_cs.tmpl", "TestAssetLoading.cs")
    runUnityEditorTemplate(tmpl, "cms_run_tests_gen_cs.tmpl", "RunCmsTests.cs")
    runUnityEditorTemplate(tmpl, "cms_locgather_gen_cs.tmpl", "CmsLocalizationGather.cs")
}
```

### 3 Execution Functions

| Function | Output Path | data |
|----------|-------------|------|
| `runUnityTemplate()` | `gUnityDestPath/` (`FS1/Assets/Scripts/Cms/`) | Directly specified |
| `runUnityTableTemplate()` | `gUnityDestPath/` | `*FCmsStructSchema` |
| `runUnityEditorTemplate()` | `{parent(gUnityDestPath)}/Editor/Cms/` | `GetSchemaForClient()` |

### Template Functions (funcMap)

| Function | Purpose | Example |
|----------|---------|---------|
| `upper` | PascalCase | `item` → `Item` |
| `camel` | camelCase | `item` → `item` |
| `snake` | snake_case | `ItemNo` → `item_no` |
| `parseFunc` | C# parse function name | `int` → `ParseInt`, `EItemType` → `ParseEnum<EItemType>` |
| `add` | Integer addition | `add 1 2` → `3` |

## Template → Output Mapping

| Template | Output | data | Content |
|----------|--------|------|---------|
| `cms_gen_cs.tmpl` | `Cms.cs` | Full | Row classes + `CmsManager` (`InitializeAsync(IAssetLoader)` runtime + `Initialize()` Editor `#if UNITY_EDITOR`) |
| `cmstype_gen_cs.tmpl` | `CmsType.cs` | Full | Type-safe ID structs (`ItemNo`, etc.) |
| `cms_table_gen_cs.tmpl` | `Cms{Name}Table.cs` | Per struct | ScriptableObject table |
| `const_gen_cs.tmpl` | `Const.cs` | Full | Constants |
| `id_gen_cs.tmpl` | `Id.cs` | Full | Entity ID (AccountId, FacilityId, etc.) |
| `enum_gen_cs.tmpl` | `Enum.cs` | Full | Enum + Extensions |
| `cms_provider_gen_cs.tmpl` | `CmsProvider.cs` | Full | `ICmsProvider` + `CmsProvider` (DI wrapper) |
| `cms_importer_gen_cs_complete.tmpl` | Editor/Cms/CmsScriptableObjectImporter.cs | Full | CSV→ScriptableObject importer (writes `Tables/*.asset`) |
| `cms_batchmode_verifier_gen_cs.tmpl` | Editor/Cms/CmsBatchModeVerifier.cs | Full | Batch-mode asset verification |
| `cms_batchmode_testrunner_gen_cs.tmpl` | Editor/Cms/CmsBatchModeTestRunner.cs | Full | Batch-mode test runner |
| `cms_importer_test_gen_cs.tmpl` | Editor/Cms/CmsScriptableObjectImporterTest.cs | Full | Importer integration tests |
| `cms_test_asset_loading_gen_cs.tmpl` | Editor/Cms/TestAssetLoading.cs | Full | Asset-loading diagnostic |
| `cms_run_tests_gen_cs.tmpl` | Editor/Cms/RunCmsTests.cs | Full | Editor menu-item test suite (uses sync `Initialize()`) |
| `cms_locgather_gen_cs.tmpl` | Editor/Cms/CmsLocalizationGather.cs | Full | CMS text → Unity Localization tables |

## Asset Location & Loading

- `cmspro.unity_asset.go` creates `{gUnityDestPath}/Tables/` for ScriptableObject `.asset` placement (outside Unity's `Resources/` folder — not auto-bundled in build, accessed via Addressables only).
- Generated `Cms.cs` exposes both paths:
  - Runtime: `await CmsManager.InitializeAsync(IAssetLoader, CancellationToken)` — `UniTask.WhenAll` over `IAssetLoader.LoadCachedAsync<T>("Cms{Name}Table")` for all tables. Addressables short alias (`CmsCrewTable`, etc.) resolved via `Cms` group.
  - Editor (`#if UNITY_EDITOR`): `CmsManager.Initialize()` — `AssetDatabase.LoadAssetAtPath` directly. Used by `RunCmsTests.cs`, `CmsBatchModeTestRunner.cs`, and other Editor tools.

## Running Codegen

```
cd go/codegen
./codegen.exe -target=cms -output=unity      # CMS Unity only
./codegen.exe -target=cms -output=all        # CMS Go + Unity
./codegen.exe -target=proto -output=all      # Protocol only
./codegen.exe                                 # all (target=all, output=all)
```

After changes to `unity_asset.go` or other `.go` files: `go build -o codegen.exe .` first.

## How to Add a New Generated File

1. Create `.tmpl` file in `go/codegen/cmspro/`
2. Add `runUnityTemplate()` or `runUnityEditorTemplate()` call in `Unity()` of `unity.go`
3. `go build -o codegen.exe .` and run codegen
4. Verify Unity compile (`unity-cli console --type error`)

## Template Writing Rules

- Go `text/template` syntax (not Jinja2)
- Iterate tables with `{{range $name, $info := .CmsStructs}}`
- Skip `IsFR`, `CodeOnly` when iterating Row fields
- Type-safe ID name: `{{upper (printf "%s_%s" $name $info.GetIdName)}}`
- Use `.CSharpType` for C# types (not `.Type`)
- Output is automatically normalized to CRLF
- Available template functions: only `upper`, `camel`, `snake`, `parseFunc`, `add` (see funcMap)

## Config Paths (config.yaml)

- `cms.golangDestPath` — Go generation output path (`go/cms`)
- `cms.unityDestPath` — Unity generation output path (`FS1/Assets/Scripts/Cms`)
- `cms.sourcePath` — Excel source path (`fs1_design_docs/excel`)
