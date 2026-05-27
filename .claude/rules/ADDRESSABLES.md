---
paths:
  - "FS1/Assets/Content/**"
  - "FS1/Assets/Scripts/Editor/Addressables/**/*.cs"
  - "FS1/Assets/AddressableAssetsData/**"
---

# Addressables Auto-Registrar

Every asset under `FS1/Assets/Content/**` (and `Assets/Scripts/Cms/Tables/`) is registered into its Addressables group automatically by `FS1/Assets/Scripts/Editor/Addressables/AddressablesAutoRegistrar.cs`.

The mapping lives in `AddressablesAutoRegistryRules.Rules` — a single array of `(folder prefix, group name, extensions...)` entries. Address is always the filename without extension.

## When You Must Edit the Rule Table

Before placing the **first asset** of a new domain/category folder, check `AddressablesAutoRegistryRules.Rules`:

- The folder prefix you are about to use is **already listed** → drop the asset in. Done.
- The folder prefix is **not listed** → add a new rule line first, then drop the asset.

A new rule line is needed whenever any of the following is new:

1. A new top-level domain folder (e.g. `Assets/Content/Battle/`).
2. A new sub-category folder under an existing domain that is not covered by an existing prefix (e.g. existing rule covers `Content/Login/Art/`, but you are adding `Content/Login/Audio/`).
3. A new file extension that an existing rule does not list (e.g. existing rule lists `.png .prefab` but you are adding `.fbx`).

## Adding a Rule Line

1. Open the corresponding Addressables group in `FS1/Assets/AddressableAssetsData/AssetGroups/`. Create the group via the Addressables Window if it does not exist.
2. Edit `AddressablesAutoRegistryRules.Rules` and add one entry. Keep extensions exact and lowercased; include the leading dot.
   ```csharp
   new RegistrationRule("Assets/Content/Battle/Art/Effects/", "Art_BattleEffects", ".png", ".prefab"),
   ```
3. Save. The editor recompiles and the next import into that folder is auto-registered.

## Failure Mode

If you skip the rule edit and place an asset under an unmapped folder, the postprocessor silently does nothing for that asset. The group will not contain it, and at runtime `Addressables.LoadAssetAsync<T>("Name")` throws `InvalidKeyException: No Location found for Key=...`.

The build-time safety net (`AddressablesAutoRegistrarBuildSync`) only sweeps folders listed in `Rules` — it cannot rescue an unmapped folder either.

## Sprite Mode Enforcement

Rules with `ForceSingleSprite = true` automatically set `spriteImportMode = Single` on PNG import via `OnPreprocessTexture`. This prevents individual icon PNGs from being imported as Multiple sprite sheets, which breaks `Addressables.LoadAssetAsync<Texture2D>()` resolution.

Currently enforced folders:
- `Assets/Content/Shared/Art/Items/` — individual item icons (one file = one icon)

When adding a new icon folder (e.g. `Assets/Content/Shared/Art/Skills/`), set `ForceSingleSprite = true` in the rule:
```csharp
new RegistrationRule("Assets/Content/Shared/Art/Skills/", "Art_Skills", true, ".png"),
```

Do NOT set `ForceSingleSprite` on folders containing sprite sheets (atlas, animation frames). Those should remain Multiple.

## UI Toolkit Icon Loading

For CMS-based dynamic icons in UI Toolkit, always load as `Texture2D` (not `Sprite`):
```csharp
Texture2D tex = await assetLoader.TryLoadCachedAsync<Texture2D>(iconAddress);
element.style.backgroundImage = new StyleBackground(tex);
```

USS `url()` is for static/fixed references only (TopBar, decorations). CMS-driven icons must use Addressables.

## Manual Resync (Recovery Tool)

**Menu:** `Tools > Addressables > Resync All Rules`

Runs the same full-sweep logic as the build-time `AddressablesAutoRegistrarBuildSync`: scans every rule folder, finds all matching assets, and ensures each one is registered in its target group with the correct address. Safe to run at any time — idempotent, only touches missing or misconfigured entries.

**When to use:**

- After external file operations (CLI copy, git checkout) where Unity's postprocessor may not have fired.
- After group YAML corruption (accidental edit, merge conflict, cleared entries).
- When `InvalidKeyException: No Location found for Key=...` appears at runtime for an asset that exists on disk under a rule-covered folder.
- As a general "make sure everything is registered" sanity check.

**CLI equivalent** (for automation or when the Editor menu is not accessible):

```bash
unity-cli exec --ignore-version-mismatch "
var t = typeof(FS1.Editor.Addressables.AddressablesAutoRegistrarBuildSync);
var m = t.GetMethod(\"ResyncAllRules\", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
var result = m.Invoke(null, null);
return $\"resync result: {result}\";
"
```

## Why `ImportAsset(ForceUpdate)` Does Not Re-Register

The auto-registrar is an `AssetPostprocessor` that fires on `OnPostprocessAllAssets`. Unity only populates the `importedAssets` array when an asset **actually changes** during import. If the asset is already in Unity's import database and the file content has not changed, `ForceUpdate` may complete without triggering the postprocessor callback. This means:

- **First import** (new file copied into the project): postprocessor fires → asset is registered. This is the normal flow.
- **Re-import of unchanged asset**: postprocessor may NOT fire → no registration recovery.
- **Group YAML cleared/corrupted**: existing assets are already imported, so no postprocessor fires for them. The only recovery paths are the **Resync menu** (`Tools > Addressables > Resync All Rules`), the **build-time safety net** (fires automatically before player builds), or direct Addressables API calls.

## Forbidden

- Do not hand-edit `AssetGroups/*.asset` YAML to add or remove entries. The postprocessor and resync tool handle registration. Manual YAML edits bypass the rule table and can corrupt the group in ways that the postprocessor cannot auto-recover from (it only fires on new imports, not on YAML changes).
- Do not introduce per-asset `[CreateAssetMenu]` or runtime calls to Addressables APIs that bypass the rule table.
- Do not use a different address scheme (e.g. folder-relative path). Address is always `Path.GetFileNameWithoutExtension(assetPath)`.
