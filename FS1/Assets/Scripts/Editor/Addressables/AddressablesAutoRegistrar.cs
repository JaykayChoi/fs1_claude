using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace FS1.Editor.Addressables
{
    /// <summary>
    /// Folder -> Addressables group mapping. Every entry says
    /// "any asset under FolderPrefix with one of the listed extensions
    /// belongs to GroupName, addressed by filename without extension."
    /// Add a new line when a new domain folder is introduced.
    /// </summary>
    internal readonly struct RegistrationRule
    {
        public readonly string FolderPrefix;
        public readonly string GroupName;
        public readonly string[] Extensions;
        // When true, PNG textures in this folder are forced to spriteMode=Single
        // on import. Individual icon PNGs must be Single so Addressables can
        // resolve them as Texture2D without sub-asset ambiguity. Only set this
        // for folders containing one-icon-per-file PNGs, NOT sprite sheets.
        public readonly bool ForceSingleSprite;

        public RegistrationRule(string folderPrefix, string groupName, params string[] extensions)
            : this(folderPrefix, groupName, false, extensions) { }

        public RegistrationRule(string folderPrefix, string groupName, bool forceSingleSprite, params string[] extensions)
        {
            FolderPrefix = folderPrefix;
            GroupName = groupName;
            ForceSingleSprite = forceSingleSprite;
            Extensions = extensions;
        }
    }

    internal static class AddressablesAutoRegistryRules
    {
        // Keep folder prefixes ending with '/'. Extensions include the leading dot.
        public static readonly RegistrationRule[] Rules =
        {
            new RegistrationRule("Assets/Scripts/Cms/Tables/",                "Cms",              ".asset"),
            new RegistrationRule("Assets/Content/Shared/Art/Items/",          "Art_Items",        true, ".png", ".prefab"),
            // Crew portrait busts (Crew_Raphael, Crew_Isabella, + placeholder portraits),
            // relocated here from Content/Homestead/Art/Characters/Crew/. ForceSingleSprite —
            // each PNG is one portrait loaded by filename as Texture2D for the dialogue overlay,
            // so it must import as spriteMode=Single (no sub-asset ambiguity at LoadAssetAsync).
            new RegistrationRule("Assets/Content/Shared/Art/Crew/",           "Art_Crew",         true, ".png"),
            // Shared UI textures loaded by filename as Texture2D via IItemIconService/Addressables
            // (e.g. Icon_Fallback — the FallbackSprite placeholder shown when an icon address fails
            // to resolve). ForceSingleSprite so each PNG imports as spriteMode=Single (no sub-asset
            // ambiguity at LoadAssetAsync<Texture2D>). Reuses the existing Art_UI group.
            new RegistrationRule("Assets/Content/Shared/Art/UI/",             "Art_UI",           true, ".png"),
            new RegistrationRule("Assets/Content/Shared/Config/",             "Config",           ".asset"),
            new RegistrationRule("Assets/Content/Homestead/Art/Facility/",    "Art_Facility",     ".png", ".controller", ".prefab"),
            // Crop-growth overlays for facility 101 (the 4x4 cropland). One composite PNG per
            // CMS Production.GrowImage value per growth stage (GoodsGrow_<crop>_1..4), each four
            // 2x2-field tiles assembled onto the 4x4 iso diamond, anchored bottom-center to overlay
            // exactly on Facility_Cropland. ForceSingleSprite — each file is one overlay sprite
            // loaded by filename, so it must import as spriteMode=Single (no sub-asset ambiguity).
            new RegistrationRule("Assets/Content/Homestead/Art/ProductionGrow/","Art_ProductionGrow", true, ".png"),
            new RegistrationRule("Assets/Content/Homestead/Art/FacilityEdit/","Art_FacilityEdit", ".png", ".prefab"),
            new RegistrationRule("Assets/Content/Homestead/Art/Characters/",  "Art_Characters",   ".png", ".prefab", ".controller"),
            new RegistrationRule("Assets/Content/Homestead/Art/BoundaryFence/","Art_Fences",      ".png", ".prefab"),
            new RegistrationRule("Assets/Content/Login/Art/",                 "Art_UI",           ".png", ".jpg", ".prefab", ".uxml"),
            // Prologue cutscene fullscreen art (prologue-1..5). NOT ForceSingleSprite —
            // these load as Texture2D backgrounds (no Sprite sub-asset needed).
            new RegistrationRule("Assets/Content/Prologue/Art/",              "Art_UI",           ".png"),
            // PrologueConfig.asset — colocated with the prologue domain (Art is above).
            // Registers into the shared "Config" group, address "PrologueConfig" (filename).
            new RegistrationRule("Assets/Content/Prologue/Config/",           "Config",           ".asset"),
            new RegistrationRule("Assets/Content/Ocean/",                     "OceanMap",         ".png", ".bytes", ".prefab", ".asset"),
        };

        public static bool TryMatch(string assetPath, out RegistrationRule matched)
        {
            if (!string.IsNullOrEmpty(assetPath))
            {
                for (int i = 0; i < Rules.Length; i++)
                {
                    RegistrationRule rule = Rules[i];
                    if (assetPath.StartsWith(rule.FolderPrefix, StringComparison.OrdinalIgnoreCase)
                        && HasMatchingExtension(assetPath, rule.Extensions))
                    {
                        matched = rule;
                        return true;
                    }
                }
            }
            matched = default;
            return false;
        }

        private static bool HasMatchingExtension(string path, string[] extensions)
        {
            for (int i = 0; i < extensions.Length; i++)
            {
                if (path.EndsWith(extensions[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }


    /// <summary>
    /// Auto-registers project assets into their target Addressables group whenever
    /// they are imported, moved, or deleted, based on AddressablesAutoRegistryRules.
    /// Address is always the filename without extension.
    /// </summary>
    public sealed class AddressablesAutoRegistrar : AssetPostprocessor
    {
        // Force spriteMode=Single on import for folders marked ForceSingleSprite.
        // Runs before the texture is imported, so the correct Sprite sub-asset
        // structure is created from the start — no reimport needed.
        private void OnPreprocessTexture()
        {
            if (!assetPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                && !assetPath.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!AddressablesAutoRegistryRules.TryMatch(assetPath, out RegistrationRule rule))
            {
                return;
            }

            if (!rule.ForceSingleSprite)
            {
                return;
            }

            TextureImporter importer = assetImporter as TextureImporter;
            if (importer != null && importer.spriteImportMode != SpriteImportMode.Single)
            {
                importer.spriteImportMode = SpriteImportMode.Single;
                Debug.Log($"[AddressablesAutoRegistrar] Forced spriteMode=Single: {assetPath}");
            }
        }

        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null)
            {
                return;
            }

            // Collects groups touched by add/move/remove so we can persist exactly
            // those group ScriptableObjects (and only those) below. Without this,
            // entries live only in memory and never reach the .asset YAML on disk
            // — the change is invisible to git and lost on editor restart.
            HashSet<AddressableAssetGroup> touchedGroups = new HashSet<AddressableAssetGroup>();
            bool changed = false;

            for (int i = 0; i < deletedAssets.Length; i++)
            {
                if (AddressablesAutoRegistryRules.TryMatch(deletedAssets[i], out _))
                {
                    string guid = AssetDatabase.AssetPathToGUID(deletedAssets[i]);
                    if (!string.IsNullOrEmpty(guid))
                    {
                        AddressableAssetEntry e = settings.FindAssetEntry(guid);
                        if (e != null)
                        {
                            touchedGroups.Add(e.parentGroup);
                            settings.RemoveAssetEntry(guid, postEvent: false);
                            changed = true;
                        }
                    }
                }
            }

            for (int i = 0; i < movedFromAssetPaths.Length; i++)
            {
                string from = movedFromAssetPaths[i];
                string to = i < movedAssets.Length ? movedAssets[i] : null;
                bool fromMatch = AddressablesAutoRegistryRules.TryMatch(from, out _);
                bool toMatch = AddressablesAutoRegistryRules.TryMatch(to, out _);
                if (fromMatch && !toMatch)
                {
                    string guid = AssetDatabase.AssetPathToGUID(to);
                    if (!string.IsNullOrEmpty(guid))
                    {
                        AddressableAssetEntry e = settings.FindAssetEntry(guid);
                        if (e != null)
                        {
                            touchedGroups.Add(e.parentGroup);
                            settings.RemoveAssetEntry(guid, postEvent: false);
                            changed = true;
                        }
                    }
                }
            }

            changed |= EnsureRegistered(settings, importedAssets, touchedGroups);
            changed |= EnsureRegistered(settings, movedAssets, touchedGroups);

            if (changed)
            {
                settings.SetDirty(AddressableAssetSettings.ModificationEvent.BatchModification, null, postEvent: true, settingsModified: true);
                SaveTouched(settings, touchedGroups);
            }
        }

        // Persists only the assets we actually touched. Avoids AssetDatabase.SaveAssets()
        // which would also flush unrelated user edits (open scenes, unsaved
        // ScriptableObjects) — surprising side effect during a postprocessor run.
        internal static void SaveTouched(
            AddressableAssetSettings settings,
            HashSet<AddressableAssetGroup> touchedGroups)
        {
            foreach (AddressableAssetGroup g in touchedGroups)
            {
                if (g != null)
                {
                    AssetDatabase.SaveAssetIfDirty(g);
                }
            }
            AssetDatabase.SaveAssetIfDirty(settings);
        }

        internal static bool EnsureRegistered(
            AddressableAssetSettings settings,
            IEnumerable<string> paths,
            HashSet<AddressableAssetGroup> touchedGroups)
        {
            if (paths == null)
            {
                return false;
            }
            bool changed = false;
            foreach (string path in paths)
            {
                if (!AddressablesAutoRegistryRules.TryMatch(path, out RegistrationRule rule))
                {
                    continue;
                }
                AddressableAssetGroup group = settings.FindGroup(rule.GroupName);
                if (group == null)
                {
                    Debug.LogWarning(
                        $"[AddressablesAutoRegistrar] Group '{rule.GroupName}' not found for asset '{path}'.");
                    continue;
                }
                string guid = AssetDatabase.AssetPathToGUID(path);
                if (string.IsNullOrEmpty(guid))
                {
                    continue;
                }
                string desiredAddress = Path.GetFileNameWithoutExtension(path);
                AddressableAssetEntry existing = settings.FindAssetEntry(guid);
                if (existing != null && existing.parentGroup == group && existing.address == desiredAddress)
                {
                    continue;
                }
                // Track both the source group (entry being moved out of) and the
                // destination group, since CreateOrMoveEntry mutates both.
                if (existing != null && existing.parentGroup != null)
                {
                    touchedGroups.Add(existing.parentGroup);
                }
                AddressableAssetEntry entry = settings.CreateOrMoveEntry(guid, group, readOnly: false, postEvent: false);
                if (entry == null)
                {
                    continue;
                }
                if (entry.address != desiredAddress)
                {
                    entry.SetAddress(desiredAddress, postEvent: false);
                }
                touchedGroups.Add(group);
                changed = true;
            }
            return changed;
        }
    }


    /// <summary>
    /// Build-time safety net: full sweep over every rule folder before player build,
    /// in case the editor's import-time postprocessor missed something (CI / manual file drops).
    /// Also exposed as a manual menu item via <see cref="ResyncAllRules"/>.
    /// </summary>
    public sealed class AddressablesAutoRegistrarBuildSync : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            int count = ResyncAllRules();
            if (count > 0)
            {
                Debug.Log($"[AddressablesAutoRegistrar] BuildSync registered {count} asset(s).");
            }
        }

        /// <summary>
        /// Scans every rule folder and ensures all matching assets are
        /// registered in their target Addressables group. Returns the number
        /// of newly registered or corrected entries.
        /// </summary>
        public static int ResyncAllRules()
        {
            AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null)
            {
                return 0;
            }

            bool changed = false;
            HashSet<AddressableAssetGroup> touchedGroups = new HashSet<AddressableAssetGroup>();
            for (int i = 0; i < AddressablesAutoRegistryRules.Rules.Length; i++)
            {
                RegistrationRule rule = AddressablesAutoRegistryRules.Rules[i];
                string folder = TrimTrailingSlash(rule.FolderPrefix);
                if (!AssetDatabase.IsValidFolder(folder))
                {
                    continue;
                }

                string[] guids = AssetDatabase.FindAssets(string.Empty, new[] { folder });
                List<string> paths = new List<string>(guids.Length);
                for (int j = 0; j < guids.Length; j++)
                {
                    paths.Add(AssetDatabase.GUIDToAssetPath(guids[j]));
                }

                if (AddressablesAutoRegistrar.EnsureRegistered(settings, paths, touchedGroups))
                {
                    changed = true;
                }
            }

            if (changed)
            {
                settings.SetDirty(
                    AddressableAssetSettings.ModificationEvent.BatchModification,
                    null, postEvent: true, settingsModified: true);
                AddressablesAutoRegistrar.SaveTouched(settings, touchedGroups);
            }

            return changed ? 1 : 0;
        }

        /// <summary>
        /// Manual menu item that triggers the same full-sweep logic as the
        /// build-time safety net. Use when Addressable entries are missing
        /// after external file operations or group YAML corruption.
        /// </summary>
        [MenuItem("Tools/Addressables/Resync All Rules")]
        private static void ResyncFromMenu()
        {
            int result = ResyncAllRules();
            if (result > 0)
            {
                Debug.Log("[AddressablesAutoRegistrar] Resync complete — entries were added or corrected.");
            }
            else
            {
                Debug.Log("[AddressablesAutoRegistrar] Resync complete — all entries are up to date.");
            }
        }

        private static string TrimTrailingSlash(string s)
        {
            return s.EndsWith("/") ? s.Substring(0, s.Length - 1) : s;
        }
    }
}
