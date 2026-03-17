using UnityEngine;
using UnityEditor;
using FS1.Cms;

namespace FS1.Editor.Cms
{
    public static class TestAssetLoading
    {
        /// <summary>
        /// Test method to debug Resources.Load issue in batch mode
        /// </summary>
        public static void TestResourcesLoad()
        {
            Debug.Log("=== TESTING RESOURCES.LOAD IN BATCH MODE ===");
            Debug.Log($"Application.isBatchMode: {Application.isBatchMode}");
            
            // Test 1: Try loading with Resources.Load
            Debug.Log("1. Testing Resources.Load...");
            var itemTableResource = Resources.Load<CmsItemTable>("Cms/CmsItemTable");
            Debug.Log($"   Resources.Load result: {(itemTableResource == null ? "NULL" : "SUCCESS")}");
            
            // Test 2: Try loading with AssetDatabase
            Debug.Log("2. Testing AssetDatabase.LoadAssetAtPath...");
            var itemTableAsset = AssetDatabase.LoadAssetAtPath<CmsItemTable>("Assets/Scripts/Cms/Resources/Cms/CmsItemTable.asset");
            Debug.Log($"   AssetDatabase.LoadAssetAtPath result: {(itemTableAsset == null ? "NULL" : "SUCCESS")}");
            
            // Test 3: Check if file exists
            Debug.Log("3. Checking file existence...");
            var fullPath = System.IO.Path.Combine(Application.dataPath, "Scripts/Cms/Resources/Cms/CmsItemTable.asset");
            Debug.Log($"   Full path: {fullPath}");
            Debug.Log($"   File exists: {System.IO.File.Exists(fullPath)}");
            
            // Test 4: List all assets in Resources/Cms
            Debug.Log("4. Listing all assets in Resources/Cms...");
            var assetPaths = AssetDatabase.FindAssets("", new[] { "Assets/Scripts/Cms/Resources/Cms" });
            foreach (var guid in assetPaths)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                Debug.Log($"   - {path}");
            }
            
            // Test 5: Try different resource paths
            Debug.Log("5. Testing different resource paths...");
            var testPaths = new[] {
                "Cms/CmsItemTable",
                "Cms/ItemTable",
                "CmsItemTable",
                "ItemTable"
            };
            
            foreach (var path in testPaths)
            {
                var testResource = Resources.Load<CmsItemTable>(path);
                Debug.Log($"   Resources.Load(\"{path}\"): {(testResource == null ? "NULL" : "SUCCESS")}");
            }
            
            Debug.Log("=== TEST COMPLETE ===");
            
            // Exit with appropriate code
            if (itemTableResource != null)
            {
                Debug.Log("✓ Resources.Load works!");
                EditorApplication.Exit(0);
            }
            else
            {
                Debug.LogError("✗ Resources.Load failed");
                EditorApplication.Exit(1);
            }
        }
    }
}