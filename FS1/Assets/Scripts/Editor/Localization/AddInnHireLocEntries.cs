using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization.Tables;

namespace FS1.Editor.Localization
{
    // One-shot editor utility that adds the 여관(inn) crew-hire UI strings to the
    // CommonUI / ConstraintMessage / ServerError StringTables (KO + EN). Idempotent:
    // re-running re-sets the values (no duplicate keys). Run once via the menu after
    // the feature lands; the entries then live in the localization assets.
    //
    // Table choice (LOCALIZATION.md §B2):
    //   - CommonUI       : static UI labels (no-crew message, refresh countdown format, intimacy format).
    //   - ConstraintMessage : the CLIENT-guard toast (inn-expired pre-check blocks the request).
    //   - ServerError    : one entry per handle:toast EErrorCode (keyed by the code's ToString());
    //                      ServerErrorService toasts these when the go server/localbackend authority rejects.
    public static class AddInnHireLocEntries
    {
        private const string Ko = "ko";
        private const string En = "en";

        [MenuItem("FS1/Localization/Add Inn Hire Entries")]
        public static void Run()
        {
            // CommonUI — static UI labels.
            Add("CommonUI", "Loc_Inn_NoCrew",
                "고용할 수 있는 동료가 없습니다", "No crew available to hire");
            Add("CommonUI", "Loc_Inn_RefreshCountdown",
                "갱신까지 {0}", "Refreshes in {0}");
            Add("CommonUI", "Loc_Inn_Intimacy",
                "{0} / 100", "{0} / 100");
            Add("CommonUI", "Loc_Inn_HireConfirm",
                "고용 실패 시 해당 동료는 이 항구의 여관에서 떠납니다. 그래도 고용을 시도하시겠습니까?",
                "If the hire fails, this crew leaves this port's inn. Attempt the hire anyway?");

            // ConstraintMessage — the client-side inn-expired guard toast.
            Add("ConstraintMessage", "Loc_InnExpired",
                "여관 정보가 만료되었습니다", "The inn info has expired");

            // ServerError — keyed by EErrorCode.ToString() (CodeStr). These are the new
            // handle:toast codes added for the crew-hire feature.
            Add("ServerError", "InnExpired",
                "여관 정보가 만료되었습니다", "The inn info has expired");
            Add("ServerError", "CrewNotInInn",
                "여관에 없는 동료입니다", "That crew is not at the inn");
            Add("ServerError", "PortLoadFailed",
                "항구 정보를 불러오지 못했습니다", "Failed to load port info");
            Add("ServerError", "PortSaveFailed",
                "항구 정보를 저장하지 못했습니다", "Failed to save port info");

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[AddInnHireLocEntries] Done — CommonUI/ConstraintMessage/ServerError entries added (KO+EN).");
        }

        private static void Add(string tableName, string key, string ko, string en)
        {
            StringTableCollection collection = LocalizationEditorSettings.GetStringTableCollection(tableName);
            if (collection == null)
            {
                Debug.LogError($"[AddInnHireLocEntries] StringTableCollection '{tableName}' not found.");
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
                Debug.LogError($"[AddInnHireLocEntries] '{collection.TableCollectionName}' has no '{locale}' table.");
                return;
            }
            StringTableEntry entry = table.GetEntry(key) ?? table.AddEntry(key, value);
            entry.Value = value;
            EditorUtility.SetDirty(table);
        }
    }
}
