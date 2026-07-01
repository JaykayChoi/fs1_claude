using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization.Tables;

namespace FS1.Editor.Localization
{
    // One-shot editor utility that adds the 공관(Gover) tile-expansion strings to the
    // ServerError / ConstraintMessage StringTables (KO + EN). Idempotent: re-running re-sets
    // the values (no duplicate keys). Run once via the menu after the feature lands.
    //
    // Table choice (LOCALIZATION.md §B2):
    //   - ServerError       : one entry per handle:toast EErrorCode (keyed by the code's CodeStr);
    //                         ServerErrorService toasts these when the go server/localbackend rejects.
    //   - ConstraintMessage : the CLIENT-guard toast (currency-short pre-check blocks the request).
    public static class AddTileExpansionLocEntries
    {
        private const string Ko = "ko";
        private const string En = "en";

        [MenuItem("FS1/Localization/Add Tile Expansion Entries")]
        public static void Run()
        {
            // ServerError — keyed by EErrorCode.ToString() (CodeStr). The two new handle:toast
            // codes for the tile-expansion feature (InsufficientItem is a shared existing code).
            Add("ServerError", "TileExpansionLevelRequired",
                "레벨이 부족합니다.", "Level requirement not met.");
            Add("ServerError", "TileExpansionMaxReached",
                "이미 최대까지 확장했습니다.", "Already fully expanded.");

            // ConstraintMessage — the client-side currency-short guard toast (GoverPopupViewModel
            // blocks the expand and toasts this instead of sending a request the authority would
            // reject with InsufficientItem).
            Add("ConstraintMessage", "Loc_TileExpansionInsufficientItem",
                "재화가 부족합니다.", "Not enough currency.");

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[AddTileExpansionLocEntries] Done — ServerError/ConstraintMessage entries added (KO+EN).");
        }

        private static void Add(string tableName, string key, string ko, string en)
        {
            StringTableCollection collection = LocalizationEditorSettings.GetStringTableCollection(tableName);
            if (collection == null)
            {
                Debug.LogError($"[AddTileExpansionLocEntries] StringTableCollection '{tableName}' not found.");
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
                Debug.LogError($"[AddTileExpansionLocEntries] '{collection.TableCollectionName}' has no '{locale}' table.");
                return;
            }
            StringTableEntry entry = table.GetEntry(key) ?? table.AddEntry(key, value);
            entry.Value = value;
            EditorUtility.SetDirty(table);
        }
    }
}
