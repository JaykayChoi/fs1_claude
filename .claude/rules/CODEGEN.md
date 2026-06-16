---
paths:
  - "go/codegen/**/*.go"
  - "go/codegen/**/*.tmpl"
  - "go/codegen/**/*.yml"
  - "go/cms/*_gen.go"
  - "go/proto/**/*.go"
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
|---|---|---|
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

The driver is `func Unity()` in `go/codegen/cmspro/unity.go` — read it for the exact
call order and guards (`option.ShouldOutputUnity()`, the per-struct `Skip` filter, and
the `option.ShouldGenerateScriptableObjects()` gate around the Editor-script block). The
durable template → output → data mapping is enumerated in the two tables below.

### 3 Execution Functions

| Function | Output Path | data |
|---|---|---|
| `runUnityTemplate()` | `gUnityDestPath/` (`FS1/Assets/Scripts/Cms/`) | Directly specified |
| `runUnityTableTemplate()` | `gUnityDestPath/` | `*FCmsStructSchema` |
| `runUnityEditorTemplate()` | `{parent(gUnityDestPath)}/Editor/Cms/` | `GetSchemaForClient()` |

### Template Functions (funcMap)

| Function | Purpose | Example |
|---|---|---|
| `upper` | PascalCase | `item` → `Item` |
| `camel` | camelCase | `item` → `item` |
| `snake` | snake_case | `ItemNo` → `item_no` |
| `parseFunc` | C# parse function name | `int` → `ParseInt`, `EItemType` → `ParseEnum<EItemType>` |
| `add` | Integer addition | `add 1 2` → `3` |

## Template → Output Mapping

| Template | Output | data | Content |
|---|---|---|---|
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
| `cms_provider_stub_gen_cs.tmpl` | Editor/Cms/CmsProviderStub.cs | Full | Test-only `abstract CmsProviderStub : ICmsProvider`; every member is `virtual` and throws. Hand-written fakes (e.g. `FakeCmsProvider`) subclass it and override only the members their subject calls, so adding a CMS table never breaks the fakes |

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
./codegen.exe                                # all (target=all, output=all)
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
- Available template functions: only `upper`, `camel`, `snake`, `parseFunc`, `add`

## Config Paths (config.yaml)

- `cms.golangDestPath` — Go generation output path (`go/cms`)
- `cms.unityDestPath` — Unity generation output path (`FS1/Assets/Scripts/Cms`)
- `cms.sourcePath` — Excel source path (`fs1_design_docs/excel`)

## Generated Files — Never Edit Manually

All files with `// AUTO-GENERATED FILE - DO NOT EDIT MANUALLY` first line. Edit the source schema/template and re-run codegen.

- `FS1/Assets/Scripts/Network/*_gen.cs` (C2L, L2C, C2E, E2C, C2P, P2C, C2Pf, Pf2C, Co, Error)
- `FS1/Assets/Scripts/Cms/{Cms,Const,Enum,Id,CmsType,CmsProvider}.cs` and `Cms{Name}Table.cs`
- `FS1/Assets/Scripts/Editor/Cms/Cms*.cs` (importer / verifier / test runner / locgather / CmsProviderStub)
- `go/cms/*_gen.go`, `go/proto/**/*.go`
