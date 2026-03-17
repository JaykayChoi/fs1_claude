using UnityEngine;
using UnityEditor;
using FS1.Cms;
using System.Linq;

namespace FS1.Editor.Cms
{
    public static class CmsBatchModeTestRunner
    {
        /// <summary>
        /// Batch mode test method that validates CmsManager loading
        /// Called from command line: Unity.exe -batchmode -nographics -quit -executeMethod FS1.Cms.Editor.CmsBatchModeTestRunner.RunTests
        /// </summary>
        public static void RunTests()
        {
            if (!Application.isBatchMode)
            {
                Debug.LogError("RunTests should only be called in batch mode.");
                return;
            }

            Debug.Log("=== CMS BATCH MODE TEST RUNNER ===");
            Debug.Log("Testing CmsManager loading with ScriptableObject assets...");
            
            try
            {
                // 1. Initialize CmsManager
                Debug.Log("1. Initializing CmsManager...");
                CmsManager.Initialize();
                
                if (!CmsManager.IsInitialized)
                {
                    Debug.LogError("✗ CmsManager failed to initialize");
                    EditorApplication.Exit(1);
                    return;
                }
                Debug.Log("   ✓ CmsManager initialized successfully");
                
                // 2. Check ItemTable
                Debug.Log("2. Checking ItemTable...");
                var itemTable = CmsManager.GetItemTable();
                if (itemTable == null)
                {
                    Debug.LogError("✗ ItemTable is null");
                    EditorApplication.Exit(1);
                    return;
                }
                
                var itemRows = CmsManager.GetAllItemRows().ToList();
                Debug.Log($"   ✓ ItemTable loaded: {itemRows.Count} rows");
                
                if (itemRows.Count == 0)
                {
                    Debug.LogError("✗ ItemTable is empty - CSV parsing or serialization failed");
                    EditorApplication.Exit(1);
                    return;
                }
                
                // 3. Check specific items
                Debug.Log("3. Checking specific items...");
                var item2 = CmsManager.GetItem(2);
                if (item2 == null)
                {
                    Debug.LogError("✗ Item 2 not found");
                    EditorApplication.Exit(1);
                    return;
                }
                Debug.Log($"   ✓ Item 2: {item2.Name} (Type: {item2.ItemType})");
                
                // 4. Check ItemBoxTable
                Debug.Log("4. Checking ItemBoxTable...");
                var itemBoxTable = CmsManager.GetItemBoxTable();
                if (itemBoxTable == null)
                {
                    Debug.LogError("✗ ItemBoxTable is null");
                    EditorApplication.Exit(1);
                    return;
                }
                
                var itemBoxRows = itemBoxTable.GetAllRows().ToList();
                Debug.Log($"   ✓ ItemBoxTable loaded: {itemBoxRows.Count} rows");
                
                // 5. Test passed
                Debug.Log("=== TEST SUMMARY ===");
                Debug.Log($"✓ CmsManager initialized: {CmsManager.IsInitialized}");
                Debug.Log($"✓ ItemTable rows: {itemRows.Count}");
                Debug.Log($"✓ ItemBoxTable rows: {itemBoxRows.Count}");
                Debug.Log($"✓ Assets loaded from: Scripts/Cms/Resources/Cms/CmsItemTable.asset and Scripts/Cms/Resources/Cms/CmsItemBoxTable.asset");
                Debug.Log($"✓ Batch mode workflow validated");
                Debug.Log("=== ALL TESTS PASSED ===");
                
                // Exit with success code
                EditorApplication.Exit(0);
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"✗ TEST FAILED: {ex.Message}");
                Debug.LogError($"Stack trace: {ex.StackTrace}");
                EditorApplication.Exit(1);
            }
        }
    }
}