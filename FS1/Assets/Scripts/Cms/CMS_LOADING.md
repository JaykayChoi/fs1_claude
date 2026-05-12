# CMS Loading

Generated CMS tables are loaded into static fields on `CmsManager`. Two initialization paths exist; they read the same `.asset` files on disk and produce identical post-init state.

## Asset Layout

```
FS1/Assets/Scripts/Cms/
├── Cms.cs                  # codegen output — CmsManager + row classes
├── CmsProvider.cs          # codegen output — ICmsProvider + CmsProvider DI wrapper
├── Cms{Name}Table.cs       # codegen output — one ScriptableObject class per CMS table
├── CmsEx.cs                # hand-written — derived lookup maps
├── CmsLocalization.cs      # hand-written — locale-aware row text accessor
└── Tables/                 # ScriptableObject .asset files (outside Unity Resources/)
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

Tables live outside `Resources/` — they are not auto-bundled into the build. Access is exclusively via Addressables (runtime) or `AssetDatabase` (Editor).

## Addressables Group

`FS1/Assets/AddressableAssetsData/AssetGroups/Cms.asset` registers all 10 table assets with short alias addresses:

| Address | Asset |
|---|---|
| `CmsCrewTable` | `Tables/CmsCrewTable.asset` |
| `CmsDefaultFacilityTable` | `Tables/CmsDefaultFacilityTable.asset` |
| `CmsDefaultItemTable` | `Tables/CmsDefaultItemTable.asset` |
| `CmsEnumTextTable` | `Tables/CmsEnumTextTable.asset` |
| `CmsFacilityTable` | `Tables/CmsFacilityTable.asset` |
| `CmsGoodsTable` | `Tables/CmsGoodsTable.asset` |
| `CmsItemBoxTable` | `Tables/CmsItemBoxTable.asset` |
| `CmsItemTable` | `Tables/CmsItemTable.asset` |
| `CmsPortTable` | `Tables/CmsPortTable.asset` |
| `CmsRegionTable` | `Tables/CmsRegionTable.asset` |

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

Cancellation token comes from `this.GetCancellationTokenOnDestroy()` on `BootstrapController` so that a scene unload mid-load aborts cleanly.

## Editor Path (`#if UNITY_EDITOR`)

```csharp
// CmsManager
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

Editor tools run before Play mode and sometimes in `-batchmode -nographics` where Addressables Fast Mode is not reliably initialized. Direct `AssetDatabase` access is the safe path there.

Both paths leave `CmsManager` in identical post-init state — downstream code (`CmsManager.GetXxx()` static accessors and `CmsProvider` / `ICmsProvider` DI wrapper) does not care which path ran.

## Consumer Access

After initialization, code reads CMS data through:

- `CmsProvider` (`ICmsProvider`) — DI-injected wrapper for ViewModels / Services / Stores. Preferred.
- `CmsManager.GetCrew(id)` / `CmsManager.GetAllCrewRows()` etc. — static accessors that `CmsProvider` delegates to. Use only when DI is not available (Editor tools, codegen output internals).
- `CmsEx.*` — derived lookup maps (e.g. `CmsEx.FacilityByNo`, `CmsEx.EnumTextRowByEnum`). See `CmsEx.cs` and CLIENT_RULE §22 ("No Raw CMS Iteration").

Never:

- Call `Resources.Load<CmsXxxTable>(...)` — tables are not under `Resources/`.
- Modify generated `Cms.cs`, `Cms{Name}Table.cs`, `CmsProvider.cs`, `CmsType.cs`, `Const.cs`, `Enum.cs`, `Id.cs` — codegen output, hand edits are lost on the next codegen run.
- Mutate row objects after load — they are shared singletons.

## Modifying CMS Schema or Adding a Table

CMS code is regenerated from `go/codegen/`. To add a new table or field:

1. Edit `go/codegen/schema/cms_type.yml` (or relevant schema file).
2. From `go/codegen/`, run:
   ```
   ./codegen.exe -target=cms -output=unity
   ```
3. Codegen regenerates `Cms.cs`, `CmsProvider.cs`, `Cms{Name}Table.cs`, and Editor scripts.
4. Run Unity batch-mode CSV importer (or the `CMS/Import All CSV to ScriptableObjects` menu item) to produce / refresh the `Tables/Cms{Name}Table.asset` files.
5. If a new table was added, register its `.asset` in the `Cms` Addressables group with the short alias `CmsXxxTable`.

For pure template changes (without schema changes), edit the `.tmpl` file under `go/codegen/cmspro/` and re-run codegen.

## File References

| File | Role |
|---|---|
| `Cms.cs` | `CmsManager.InitializeAsync` / `Initialize` + row classes (codegen) |
| `CmsProvider.cs` | `ICmsProvider` + `CmsProvider` DI wrapper (codegen) |
| `Cms{Name}Table.cs` | ScriptableObject table class (codegen) |
| `CmsEx.cs` | Derived lookup maps (hand-written) |
| `CmsLocalization.cs` | Locale-aware text accessor used by codegen rows (hand-written) |
| `Tables/*.asset` | ScriptableObject data (asset, generated by Unity batch-mode importer from CSV) |
| `FS1/Assets/AddressableAssetsData/AssetGroups/Cms.asset` | Addressables group registering all 10 tables with short aliases |
| `FS1/Assets/Scripts/Core/Assets/IAssetLoader.cs` | Loader interface used by `InitializeAsync` |
| `FS1/Assets/Scripts/Core/Assets/AddressablesAssetLoader.cs` | Addressables-backed implementation |
| `FS1/Assets/Scripts/Core/BootstrapController.cs` | Calls `InitializeAsync` on app start |
| `FS1/Assets/Scripts/Editor/Cms/RunCmsTests.cs` etc. | Editor tools using sync `Initialize()` |
| `go/codegen/cmspro/cms_gen_cs.tmpl` | Template producing `Cms.cs` |
| `go/codegen/cmspro/unity_asset.go` | Codegen path setup (creates `Tables/` folder) |
