using FS1.Core.Config;
using FS1.Game.Camera;
using FS1.Game.Player;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FS1.Editor
{
    public static class GameConfigSetup
    {
        private const string AssetPath = "Assets/Resources/Config/GameConfig.asset";

        [MenuItem("FS1/Setup GameConfig in Scene")]
        public static void SetupGameConfig()
        {
            // 1. Resources/Config 폴더 생성
            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
            {
                AssetDatabase.CreateFolder("Assets", "Resources");
            }

            if (!AssetDatabase.IsValidFolder("Assets/Resources/Config"))
            {
                AssetDatabase.CreateFolder("Assets/Resources", "Config");
            }

            // 2. GameConfig asset 생성 (없으면)
            var config = AssetDatabase.LoadAssetAtPath<GameConfig>(AssetPath);
            if (config == null)
            {
                config = ScriptableObject.CreateInstance<GameConfig>();
                // controlMode 필드는 private — SerializedObject 로 설정 (GameConfig.cs 규칙:
                // public 필드/접근자 추가 금지, 에디터 도구도 SerializedObject 경로를 사용).
                var newSo = new SerializedObject(config);
                newSo.FindProperty("controlMode").enumValueIndex = (int)ControlMode.Manual;
                newSo.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(config, AssetPath);
                AssetDatabase.SaveAssets();
                Debug.Log($"[FS1] GameConfig asset 생성: {AssetPath}");
            }
            else
            {
                Debug.Log($"[FS1] 기존 GameConfig asset 사용: {AssetPath}");
            }

            // 3. CameraFollow에 GameConfig 연결
            var cameraFollow = Object.FindAnyObjectByType<CameraFollow>();
            if (cameraFollow != null)
            {
                var so = new SerializedObject(cameraFollow);
                so.FindProperty("gameConfig").objectReferenceValue = config;
                so.ApplyModifiedProperties();
                Debug.Log("[FS1] CameraFollow → GameConfig 연결 완료");
            }
            else
            {
                Debug.LogWarning("[FS1] CameraFollow를 씬에서 찾지 못했습니다");
            }

            // 4. PlayerController에 GameConfig 연결
            var playerController = Object.FindAnyObjectByType<PlayerController>();
            if (playerController != null)
            {
                var so = new SerializedObject(playerController);
                so.FindProperty("gameConfig").objectReferenceValue = config;
                so.ApplyModifiedProperties();
                Debug.Log("[FS1] PlayerController → GameConfig 연결 완료");
            }
            else
            {
                Debug.LogWarning("[FS1] PlayerController를 씬에서 찾지 못했습니다");
            }

            // 5. 씬 저장
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            EditorSceneManager.SaveOpenScenes();

            Debug.Log("[FS1] Setup 완료! Play Mode로 테스트하세요.");
        }
    }
}
