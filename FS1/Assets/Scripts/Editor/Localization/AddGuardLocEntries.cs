using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization.Tables;

namespace FS1.Editor.Localization
{
    // One-shot editor utility that adds the client-guard ConstraintMessage strings (KO + EN)
    // for the pre-flight guards that block a doomed server request. Idempotent: re-running
    // re-sets the values (no duplicate keys). Run once via the menu after the feature lands;
    // the entries then live in the localization assets.
    //
    // Loc_StorageFull (the mail receive / receiveAll storage-cap guard) is NOT re-added here —
    // it already exists in the ConstraintMessage table (production's collect guard uses it).
    public static class AddGuardLocEntries
    {
        private const string Ko = "ko";
        private const string En = "en";

        [MenuItem("FS1/Localization/Add Guard Loc Entries")]
        public static void Run()
        {
            // ConstraintMessage — the inn-hire affordability guard toast (gold < HireItemAmount).
            Add("ConstraintMessage", "Loc_NotEnoughGold",
                "골드가 부족합니다", "Not enough gold");

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[AddGuardLocEntries] Done — ConstraintMessage/Loc_NotEnoughGold added (KO+EN).");
        }

        private static void Add(string tableName, string key, string ko, string en)
        {
            StringTableCollection collection = LocalizationEditorSettings.GetStringTableCollection(tableName);
            if (collection == null)
            {
                Debug.LogError($"[AddGuardLocEntries] StringTableCollection '{tableName}' not found.");
                return;
            }
            if (collection.SharedData.GetEntry(key) == null)
            {
                collection.SharedData.AddKey(key);
                EditorUtility.SetDirty(collection.SharedData);
            }
            SetValue(collection, Ko, key, ko);
            SetValue(collection, En, key, en);
        }

        private static void SetValue(StringTableCollection collection, string locale, string key, string value)
        {
            var table = collection.GetTable(locale) as StringTable;
            if (table == null)
            {
                Debug.LogError($"[AddGuardLocEntries] '{collection.TableCollectionName}' has no '{locale}' table.");
                return;
            }
            StringTableEntry entry = table.GetEntry(key) ?? table.AddEntry(key, value);
            entry.Value = value;
            EditorUtility.SetDirty(table);
        }
    }
}
