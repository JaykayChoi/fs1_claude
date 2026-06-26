using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization.Tables;

namespace FS1.Editor.Localization
{
    // One-shot editor utility that adds the global server-request input blocker's two
    // ConstraintMessage strings (KO + EN): the orphan-timeout toast and the Stage-2
    // force-release button label. Mirrors AddGuardLocEntries — idempotent (re-running
    // re-sets the values, no duplicate keys). Run once via the menu; the entries then
    // live in the localization assets and ServerRequestBlockService / InputBlockOverlay
    // resolve them via CmsLocalization.Get instead of the inline fallbacks.
    public static class AddServerBlockLocEntries
    {
        private const string Ko = "ko";
        private const string En = "en";

        [MenuItem("FS1/Localization/Add ServerBlock Loc Entries")]
        public static void Run()
        {
            // Orphan-timeout toast (shown when a tracked request passes the 15s watchdog).
            Add("ConstraintMessage", "Loc_ServerResponseDelayed",
                "서버 응답이 지연되고 있습니다", "The server is taking longer than expected");

            // Stage-2 manual force-release button label on the input-block overlay.
            Add("ConstraintMessage", "Loc_ServerBlockCancel",
                "취소", "Cancel");

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[AddServerBlockLocEntries] Done — Loc_ServerResponseDelayed + "
                + "Loc_ServerBlockCancel added to ConstraintMessage (KO+EN).");
        }

        private static void Add(string tableName, string key, string ko, string en)
        {
            StringTableCollection collection = LocalizationEditorSettings.GetStringTableCollection(tableName);
            if (collection == null)
            {
                Debug.LogError($"[AddServerBlockLocEntries] StringTableCollection '{tableName}' not found.");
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
                Debug.LogError($"[AddServerBlockLocEntries] '{collection.TableCollectionName}' has no '{locale}' table.");
                return;
            }
            StringTableEntry entry = table.GetEntry(key) ?? table.AddEntry(key, value);
            entry.Value = value;
            EditorUtility.SetDirty(table);
        }
    }
}
