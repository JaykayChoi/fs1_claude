---
paths:
  - "FS1/Assets/Content/**"
  - "FS1/Assets/Scripts/Editor/Addressables/**/*.cs"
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

## Forbidden

- Do not hand-edit `AssetGroups/*.asset` YAML to add entries. The postprocessor handles it.
- Do not introduce per-asset `[CreateAssetMenu]` or runtime calls to Addressables APIs that bypass the rule table.
- Do not use a different address scheme (e.g. folder-relative path). Address is always `Path.GetFileNameWithoutExtension(assetPath)`.
