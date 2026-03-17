using UnityEngine;
using FS1.Cms;
using System.Linq;

namespace FS1.Test.Cms
{
public class TestCmsManagerLoading : MonoBehaviour
{
    void Start()
    {
        Debug.Log("=== Testing CmsManager ScriptableObject Loading ===");
        
        try
        {
            // Test 1: Initialize CmsManager
            Debug.Log("Test 1: Initializing CmsManager...");
            CmsManager.Initialize();
            Debug.Log($"✓ CmsManager initialized: {CmsManager.IsInitialized}");
            
            // Test 2: Get ItemTable
            Debug.Log("Test 2: Getting ItemTable...");
            var itemTable = CmsManager.GetItemTable();
            if (itemTable != null)
            {
                Debug.Log($"✓ ItemTable loaded: {itemTable.AssetName}");
                Debug.Log($"  Simple Name: {itemTable.SimpleName}");
                
                // Test 3: Get rows
                var rows = CmsManager.GetAllItemRows();
                Debug.Log($"  Row count: {rows.Count()}");
                
                if (rows.Count() > 0)
                {
                    Debug.Log($"✓ ItemTable has data!");
                    foreach (var row in rows.Take(3))
                    {
                        Debug.Log($"  - Item {row.No}: {row.Name}");
                    }
                }
                else
                {
                    Debug.Log($"⚠ ItemTable is empty (CSV parsing issue)");
                }
            }
            else
            {
                Debug.LogError($"✗ Failed to load ItemTable");
            }
            
            // Test 4: Get ItemBoxTable
            Debug.Log("Test 3: Getting ItemBoxTable...");
            var itemBoxTable = CmsManager.GetItemBoxTable();
            if (itemBoxTable != null)
            {
                Debug.Log($"✓ ItemBoxTable loaded: {itemBoxTable.AssetName}");
            }
            else
            {
                Debug.LogError($"✗ Failed to load ItemBoxTable");
            }
            
            // Test 5: Clear
            Debug.Log("Test 4: Clearing CmsManager...");
            CmsManager.Clear();
            Debug.Log($"✓ CmsManager cleared: {!CmsManager.IsInitialized}");
            
            Debug.Log("=== All tests completed ===");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"Test failed with exception: {e.Message}");
            Debug.LogError($"Stack trace: {e.StackTrace}");
        }
    }
}
}