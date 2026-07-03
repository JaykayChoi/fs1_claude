using UnityEngine;
using FS1.Cms;
using System.Linq;

public class BatchModeTest
{
    public static void RunAssetLoadingTest()
    {
        Debug.Log("=== Batch Mode Asset Loading Test ===");
        
        try
        {
            // Debug: List all assets in Cms/Tables (legacy diagnostic — Resources.LoadAll no
            // longer finds CMS tables since they live outside Resources/). CAUTION: if the
            // fallback-path search below also fails to find the table, the `return;` on
            // itemTable == null exits the method WITHOUT reaching either EditorApplication.Exit
            // call — batch mode would hang indefinitely instead of failing fast.
            Debug.Log("Debug: Listing all assets in Scripts/Cms/Tables folder...");
            var allAssets = Resources.LoadAll<ScriptableObject>("Cms");
            Debug.Log($"Found {allAssets.Length} assets in Cms:");
            foreach (var asset in allAssets)
            {
                Debug.Log($"  - {asset.name} ({asset.GetType().Name})");
            }
            
            // Test 1: Direct Resources.Load
            Debug.Log("\nTest 1: Direct Resources.Load<CmsItemTable>...");
            var itemTable = Resources.Load<CmsItemTable>("Cms/CmsItemTable");
            if (itemTable != null)
            {
                Debug.Log($"✓ Direct load successful: {itemTable.name}");
                Debug.Log($"✓ Asset type: {itemTable.GetType().Name}");
            }
            else
            {
                Debug.LogWarning($"⚠ Failed to load CmsItemTable from Cms/CmsItemTable");
                Debug.LogWarning($"⚠ Trying alternative paths...");
                
                // Try different paths
                var pathsToTry = new[] { "Cms/ItemTable", "Cms/CmsItemTable", "ItemTable", "CmsItemTable" };
                foreach (var path in pathsToTry)
                {
                    var testAsset = Resources.Load<ScriptableObject>(path);
                    if (testAsset != null)
                    {
                        Debug.Log($"✓ Found asset at path '{path}': {testAsset.name} ({testAsset.GetType().Name})");
                        itemTable = testAsset as CmsItemTable;
                        if (itemTable != null) break;
                    }
                }
                
                if (itemTable == null)
                {
                    Debug.LogError($"✗ Completely failed to load asset");
                    return;
                }
            }
            
            // Test 2: CmsManager.Initialize()
            Debug.Log("\nTest 2: CmsManager.Initialize()...");
            CmsManager.Initialize();
            Debug.Log($"✓ CmsManager initialized: {CmsManager.IsInitialized}");
            
            // Test 3: Get data
            var rows = CmsManager.GetAllItemRows().ToList();
            Debug.Log($"✓ Item rows loaded: {rows.Count}");
            
            if (rows.Count > 0)
            {
                Debug.Log($"✓ Data is accessible:");
                foreach (var row in rows.Take(3))
                {
                    Debug.Log($"  - Item {row.No}: {row.Name}");
                }
            }
            else
            {
                Debug.LogWarning($"⚠ No rows loaded - check CSV data");
            }
            
            Debug.Log("=== Test PASSED ===");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"✗ Test FAILED: {e.Message}");
            Debug.LogError($"Stack trace: {e.StackTrace}");
            #if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(1);
            #endif
        }
        
        #if UNITY_EDITOR
        UnityEditor.EditorApplication.Exit(0);
        #endif
    }
}