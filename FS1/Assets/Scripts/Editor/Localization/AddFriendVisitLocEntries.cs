using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization.Tables;

namespace FS1.Editor.Localization
{
    // One-shot editor utility that registers the friend-homestead-visit UI strings (KO + EN) in the
    // CommonUI String Table. Idempotent: re-running re-sets the values (no duplicate keys). Run once
    // via the menu after the feature lands; the entries then live in the localization assets and the
    // runtime code references the keys with NO in-code Korean fallback (LOCALIZATION.md General: a
    // non-CMS display string is registered here before use, never left as a literal in code).
    public static class AddFriendVisitLocEntries
    {
        private const string Ko = "ko";
        private const string En = "en";

        [MenuItem("FS1/Localization/Add Friend Visit Loc Entries")]
        public static void Run()
        {
            // CommonUI — the 돌아가기 medal label shown while visiting a friend's homestead
            // (VisitorBottomButtonsSection).
            Add("CommonUI", "Loc_Nav_GoHome", "돌아가기", "Go Home");
            // CommonUI — the "can't visit" toast (empty friend/visit payload: Steam single-player, or a
            // friend with no placed facilities) raised by GameSceneService.
            Add("CommonUI", "Loc_FriendVisitUnavailable",
                "지금은 방문할 수 없습니다.", "You can't visit right now.");

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[AddFriendVisitLocEntries] Done — CommonUI/Loc_Nav_GoHome + Loc_FriendVisitUnavailable added (KO+EN).");
        }

        private static void Add(string tableName, string key, string ko, string en)
        {
            StringTableCollection collection = LocalizationEditorSettings.GetStringTableCollection(tableName);
            if (collection == null)
            {
                Debug.LogError($"[AddFriendVisitLocEntries] StringTableCollection '{tableName}' not found.");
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
                Debug.LogError($"[AddFriendVisitLocEntries] '{collection.TableCollectionName}' has no '{locale}' table.");
                return;
            }
            StringTableEntry entry = table.GetEntry(key) ?? table.AddEntry(key, value);
            entry.Value = value;
            EditorUtility.SetDirty(table);
        }
    }
}
