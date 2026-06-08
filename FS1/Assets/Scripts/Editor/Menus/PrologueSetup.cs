using System.Collections.Generic;
using FS1.Core.Config;
using FS1.Core.DI;
using FS1.Views.Prologue;
using UnityEditor;
using UnityEditor.Localization;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Localization.Tables;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace FS1.Editor
{
    // One-shot (idempotent, re-runnable) setup for the prologue cutscene:
    //   1. PrologueConfig.asset (Content/Prologue/Config — auto-registers into the
    //      Config Addressables group, address "PrologueConfig").
    //   2. PrologueOverlay.prefab (UIDocument: DefaultPanelSettings +
    //      prologue-overlay.uxml + sortingOrder 160 — above the persistent HUD and
    //      LoadingOverlay(150), below ToastMsg(200) — + the PrologueOverlay component).
    //   3. BootstrapScene ProjectLifetimeScope slot wiring (prologueOverlayPrefab +
    //      prologueConfig — both private [SerializeField], so SerializedObject per
    //      the GameConfigSetup convention).
    //   4. The `Prologue` StringTableCollection (ko per PRD §4 + en translations).
    //
    // Run AFTER the 5 PNGs are in Assets/Content/Prologue/Art/ (the Addressables
    // auto-registrar rule addresses them prologue-1..5 on import).
    public static class PrologueSetup
    {
        private const string ConfigAssetPath = "Assets/Content/Prologue/Config/PrologueConfig.asset";
        private const string PrefabPath = "Assets/Prefabs/UI/PrologueOverlay.prefab";
        private const string UxmlPath = "Assets/Scripts/UI/Prologue/prologue-overlay.uxml";
        private const string PanelSettingsPath = "Assets/Settings/DefaultPanelSettings.asset";
        private const string BootstrapScenePath = "Assets/Scenes/BootstrapScene.unity";
        private const string TablesFolder = "Assets/Localization/Tables";
        private const string TableName = "Prologue";

        // Above the persistent HUD (0) + LoadingOverlay (150); below ToastMsg (200) —
        // the sort-order gate from the plan (the HUD is created beneath the overlay
        // at the Homestead reveal, before the overlay fades out).
        private const float OverlaySortingOrder = 160f;

        // PRD §4 — the authoritative ko strings + en translations. Owner
        // decision: the original 0-B/0-C cards are merged into one sentence on
        // prologue_title_002 (prologue_title_003 is removed from the table).
        private static readonly (string Key, string Ko, string En)[] Entries =
        {
            ("prologue_title_001", "1690년, 신대륙", "1690, The New World"),
            ("prologue_title_002", "역병이 번진 강가 마을 임시 치료소",
                "A makeshift infirmary in a plague-stricken village by the river"),
            ("prologue_dialogue_001", "포위됐어! 도망쳐야 돼!", "We're surrounded! We have to run!"),
            ("prologue_dialogue_002", "젠장, 어디로 가야 되지?", "Damn it, which way do we go?"),
            ("prologue_dialogue_003", "카야 아저씨야! 저쪽으로 가자!", "It's old Kaya! Let's go that way!"),
            ("prologue_dialogue_004", "저 배를 타라! 강을 따라가!", "Get on that boat! Follow the river!"),
            ("prologue_dialogue_005", "여기서 잠깐 쉬어가자.", "Let's rest here a moment."),
        };

        [MenuItem("FS1/Setup Prologue (Config + Prefab + Wiring + StringTable)")]
        public static void SetupPrologue()
        {
            PrologueConfig config = EnsureConfigAsset();
            PrologueOverlay prefab = EnsureOverlayPrefab();
            EnsureStringTable();
            WireBootstrapScene(config, prefab);

            Debug.Log("[PrologueSetup] 완료 — config / prefab / StringTable / BootstrapScene 연결.");
        }

        private static PrologueConfig EnsureConfigAsset()
        {
            var config = AssetDatabase.LoadAssetAtPath<PrologueConfig>(ConfigAssetPath);
            if (config == null)
            {
                config = ScriptableObject.CreateInstance<PrologueConfig>();
                AssetDatabase.CreateAsset(config, ConfigAssetPath);
                AssetDatabase.SaveAssets();
                Debug.Log($"[PrologueSetup] PrologueConfig 생성: {ConfigAssetPath}");
            }
            else
            {
                Debug.Log($"[PrologueSetup] 기존 PrologueConfig 사용: {ConfigAssetPath}");
            }
            return config;
        }

        private static PrologueOverlay EnsureOverlayPrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<PrologueOverlay>() != null)
            {
                Debug.Log($"[PrologueSetup] 기존 PrologueOverlay prefab 사용: {PrefabPath}");
                return existing.GetComponent<PrologueOverlay>();
            }

            var panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UxmlPath);
            if (panelSettings == null || uxml == null)
            {
                Debug.LogError(
                    $"[PrologueSetup] PanelSettings({panelSettings != null}) / UXML({uxml != null}) " +
                    "로드 실패 — prefab 생성 중단.");
                return null;
            }

            var go = new GameObject("PrologueOverlay");
            try
            {
                var doc = go.AddComponent<UIDocument>();
                doc.panelSettings = panelSettings;
                doc.visualTreeAsset = uxml;
                doc.sortingOrder = OverlaySortingOrder;
                go.AddComponent<PrologueOverlay>();

                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, PrefabPath);
                Debug.Log($"[PrologueSetup] PrologueOverlay prefab 생성: {PrefabPath} (sortingOrder {OverlaySortingOrder})");
                return prefab.GetComponent<PrologueOverlay>();
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        private static void EnsureStringTable()
        {
            StringTableCollection collection =
                LocalizationEditorSettings.GetStringTableCollection(TableName);
            if (collection == null)
            {
                collection = LocalizationEditorSettings.CreateStringTableCollection(
                    TableName, TablesFolder);
                Debug.Log($"[PrologueSetup] StringTableCollection 생성: {TableName}");
            }

            foreach ((string key, string ko, string en) in Entries)
            {
                SetEntry(collection, "ko", key, ko);
                SetEntry(collection, "en", key, en);
            }

            EditorUtility.SetDirty(collection);
            EditorUtility.SetDirty(collection.SharedData);
            foreach (LazyLoadReference<LocalizationTable> tableRef in collection.Tables)
            {
                if (tableRef.asset != null)
                {
                    EditorUtility.SetDirty(tableRef.asset);
                }
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[PrologueSetup] StringTable '{TableName}' 항목 {Entries.Length}건 (ko/en) 기록.");
        }

        private static void SetEntry(
            StringTableCollection collection, string localeCode, string key, string value)
        {
            var table = collection.GetTable(localeCode) as StringTable;
            if (table == null)
            {
                Debug.LogWarning($"[PrologueSetup] '{localeCode}' StringTable 없음 — 항목 스킵: {key}");
                return;
            }
            table.AddEntry(key, value);
        }

        private static void WireBootstrapScene(PrologueConfig config, PrologueOverlay prefab)
        {
            if (config == null || prefab == null)
            {
                Debug.LogError("[PrologueSetup] config/prefab 누락 — BootstrapScene 연결 중단.");
                return;
            }

            Scene scene = EditorSceneManager.OpenScene(BootstrapScenePath, OpenSceneMode.Single);
            var scope = Object.FindAnyObjectByType<ProjectLifetimeScope>();
            if (scope == null)
            {
                Debug.LogError("[PrologueSetup] BootstrapScene 에서 ProjectLifetimeScope 미발견.");
                return;
            }

            var so = new SerializedObject(scope);
            so.FindProperty("prologueOverlayPrefab").objectReferenceValue = prefab;
            so.FindProperty("prologueConfig").objectReferenceValue = config;
            so.ApplyModifiedProperties();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[PrologueSetup] ProjectLifetimeScope ← prologueOverlayPrefab / prologueConfig 연결 + 씬 저장.");
        }
    }
}
