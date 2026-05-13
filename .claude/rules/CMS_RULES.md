---
paths:
  - "FS1/Assets/Scripts/Cms/**/*.cs"
  - "FS1/Assets/Scripts/Editor/Cms/**/*.cs"
---

# CMS Rules

## Never modify CMS-generated files

`Cms.cs`, `Const.cs`, `Enum.cs`, `Id.cs`, `CmsType.cs`, `CmsProvider.cs`, and the per-table `Cms{Name}Table.cs` are codegen output. Access via `ICmsProvider` (DI singleton) and `CmsEx` only.

To change generated output, edit the source schema/template under `go/codegen/` and re-run codegen (see `CODEGEN.md`).

## CmsEx — No Raw CMS Iteration

Do not iterate `CmsManager.GetAllXxxRows()` to find rows by non-primary fields. Add a derived `Dictionary` to `CmsEx.cs` and use it.

```csharp
// Correct
if (CmsEx.EnumTextRowByEnum.TryGetValue("EConstructCategory", out var row)) { ... }

// Forbidden
foreach (var row in CmsManager.GetAllEnumTextRows())
    if (row.Enum == "EConstructCategory") { ... }
```

How to add a new derived map:
1. Add a private backing field + public lazy property to `CmsEx`.
2. Build the map once in a private `LoadXxx()`.
3. Reset the field in `Clear()`.
4. Use the property at call sites — never `GetAllXxxRows()` for lookups.
5. Add `CmsEx.Clear()` next to every `CmsManager.Clear()`.

## Asset Layout

```
FS1/Assets/Scripts/Cms/
├── Cms.cs                  # codegen — CmsManager + row classes
├── CmsProvider.cs          # codegen — ICmsProvider + CmsProvider DI wrapper
├── Cms{Name}Table.cs       # codegen — one ScriptableObject class per CMS table
├── CmsEx.cs                # hand-written — derived lookup maps
├── CmsLocalization.cs      # hand-written — locale-aware row text accessor
└── Tables/                 # ScriptableObject .asset files (outside Resources/)
    ├── CmsCrewTable.asset
    ├── CmsDefaultFacilityTable.asset
    ├── CmsDefaultItemTable.asset
    ├── CmsEnumTextTable.asset
    ├── CmsFacilityTable.asset
    ├── CmsGoodsTable.asset
    ├── CmsItemBoxTable.asset
    ├── CmsItemTable.asset
    ├── CmsPortTable.asset
    └── CmsRegionTable.asset
```

Tables live outside `Resources/` — not auto-bundled into the build. Access is exclusively via Addressables (runtime) or `AssetDatabase` (Editor).

## Addressables Group

`FS1/Assets/AddressableAssetsData/AssetGroups/Cms.asset` registers all 10 table assets with short alias addresses matching the class name (`CmsCrewTable`, `CmsFacilityTable`, etc.).

When codegen produces a new table (`CmsXxxTable.cs` + `Tables/CmsXxxTable.asset`), add a matching entry to the `Cms` group with `m_Address = "CmsXxxTable"` and `m_GUID` from the asset's `.meta`.

## Runtime Path (Play mode / shipped build)

```csharp
// BootstrapController
private async UniTask InitializeCmsAsync()
{
    await LocalizationSettings.InitializationOperation.Task;
    if (!CmsManager.IsInitialized)
    {
        await CmsManager.InitializeAsync(assetLoader, this.GetCancellationTokenOnDestroy());
    }
}
```

`CmsManager.InitializeAsync`:

1. Runs 10 `UniTask.WhenAll` parallel loads via `IAssetLoader.LoadCachedAsync<T>("CmsXxxTable", ct)` (`AddressablesAssetLoader` under the hood — `Addressables.LoadAssetAsync<T>`).
2. After all tables resolve, runs each table's `.Initialize()` (row → dictionary build).
3. Runs `ResolveForeignKeys()` to wire FK row references.
4. Sets `isInitialized = true`.

Cancellation token comes from `this.GetCancellationTokenOnDestroy()` so a scene unload mid-load aborts cleanly.

## Editor Path (`#if UNITY_EDITOR`)

```csharp
public static void Initialize()
{
    // Sync AssetDatabase.LoadAssetAtPath<T>(TablesAssetFolder + "CmsXxxTable.asset")
    // for each table, then .Initialize() + ResolveForeignKeys().
}
```

Used by Editor menu items and batch-mode tools:
- `CMS/Run All Tests` (`RunCmsTests.cs`)
- `CmsBatchModeTestRunner` (Unity batch mode CSV import + verify)
- `CmsBatchModeVerifier`
- `CmsScriptableObjectImporterTest`
- `TestAssetLoading`

Editor tools sometimes run in `-batchmode -nographics` where Addressables Fast Mode is not reliably initialized — direct `AssetDatabase` is the safe path.

Both paths leave `CmsManager` in identical post-init state — downstream code (`CmsManager.GetXxx()` static accessors and `CmsProvider` / `ICmsProvider` DI wrapper) does not care which path ran.

## Consumer Access

After initialization:

- `CmsProvider` (`ICmsProvider`) — DI-injected wrapper for ViewModels / Services / Stores. Preferred.
- `CmsManager.GetCrew(id)` / `CmsManager.GetAllCrewRows()` etc. — static accessors; use only when DI is not available (Editor tools, codegen output internals).
- `CmsEx.*` — derived lookup maps (e.g. `CmsEx.FacilityByNo`, `CmsEx.EnumTextRowByEnum`).

Never:
- Call `Resources.Load<CmsXxxTable>(...)` — tables are not under `Resources/`.
- Modify generated `Cms.cs`, `Cms{Name}Table.cs`, `CmsProvider.cs`, `CmsType.cs`, `Const.cs`, `Enum.cs`, `Id.cs`.
- Mutate row objects after load — shared singletons.

## Modifying CMS Schema or Adding a Table

1. Edit `go/codegen/schema/cms_type.yml` (or relevant schema file).
2. From `go/codegen/`, run `./codegen.exe -target=cms -output=unity`.
3. Codegen regenerates `Cms.cs`, `CmsProvider.cs`, `Cms{Name}Table.cs`, and Editor scripts.
4. Run Unity batch-mode CSV importer (or `CMS/Import All CSV to ScriptableObjects` menu item) to produce/refresh `Tables/Cms{Name}Table.asset`.
5. If a new table was added, register its `.asset` in the `Cms` Addressables group with short alias `CmsXxxTable`.

For pure template changes (no schema change), edit `.tmpl` under `go/codegen/cmspro/` and re-run codegen.
