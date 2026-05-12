using UnityEngine;
using FS1.Cms;
using System.Linq;

public static class TestCmsBatchMode
{
    [UnityEditor.MenuItem("CMS/Test ScriptableObject Loading (Batch Mode)")]
    public static void TestScriptableObjectLoading()
    {
        Debug.Log("=== Testing CmsManager ScriptableObject Loading (Batch Mode) ===");
        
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
                    Debug.Log($"⚠ ItemTable is empty (CSV parsing or serialization issue)");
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
                
                // Test 5: Get ItemBox rows
                var itemBoxRows = CmsManager.GetAllItemBoxRows();
                Debug.Log($"  ItemBox row count: {itemBoxRows.Count()}");
                
                if (itemBoxRows.Count() > 0)
                {
                    Debug.Log($"✓ ItemBoxTable has data!");
                    foreach (var row in itemBoxRows.Take(3))
                    {
                        Debug.Log($"  - ItemBox {row.No}: ExchangeRatio={row.ExchangeRatio}, ExchangeItemNo count={row.ExchangeItemNo?.Count ?? 0}");
                    }
                }
                else
                {
                    Debug.Log($"⚠ ItemBoxTable is empty");
                }
            }
            else
            {
                Debug.LogError($"✗ Failed to load ItemBoxTable");
            }
            
            // Test 6: Clear
            Debug.Log("Test 4: Clearing CmsManager...");
            CmsManager.Clear();
            CmsEx.Clear();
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