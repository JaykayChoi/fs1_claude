using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace FS1.Test.Cms
{
public class ScriptReferenceValidationTest
{
#if UNITY_EDITOR
    public static void ValidateScriptReferences()
    {
        Debug.Log("=== Script Reference Validation Test ===");
        
        var assetPaths = new[]
        {
            "Assets/Scripts/Cms/Resources/Cms/CmsItemTable.asset",
            "Assets/Scripts/Cms/Resources/Cms/CmsItemBoxTable.asset"
        };
        
        bool allValid = true;
        
        foreach (var assetPath in assetPaths)
        {
            Debug.Log($"Checking: {assetPath}");
            
            var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(assetPath);
            if (asset == null)
            {
                Debug.LogError($"✗ Failed to load asset: {assetPath}");
                allValid = false;
                continue;
            }
            
            var serializedObject = new SerializedObject(asset);
            var scriptProperty = serializedObject.FindProperty("m_Script");
            
            if (scriptProperty == null || scriptProperty.objectReferenceValue == null)
            {
                Debug.LogError($"✗ Broken script reference in: {assetPath}");
                allValid = false;
            }
            else
            {
                var script = scriptProperty.objectReferenceValue as MonoScript;
                if (script != null)
                {
                    Debug.Log($"✓ Valid script reference: {script.name} (GUID: {AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(script))})");
                }
                else
                {
                    Debug.Log($"✓ Script reference exists but not MonoScript");
                }
            }
        }
        
        if (allValid)
        {
            Debug.Log("=== All script references are valid ===");
        }
        else
        {
            Debug.LogError("=== Some script references are broken ===");
        }
    }
#endif
}
}