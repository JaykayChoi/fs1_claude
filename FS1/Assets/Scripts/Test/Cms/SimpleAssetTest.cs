using UnityEngine;
using FS1.Cms;
using System.Linq;

namespace FS1.Test.Cms
{
public class SimpleAssetTest : MonoBehaviour
{
    void Start()
    {
        Debug.Log("=== Simple Asset Loading Test ===");
        
        // Test 1: Direct Resources.Load
        Debug.Log("Test 1: Direct Resources.Load<CmsItemTable>...");
        var itemTable = Resources.Load<CmsItemTable>("Cms/CmsItemTable");
        if (itemTable != null)
        {
            Debug.Log($"✓ Direct load successful: {itemTable.name}");
            Debug.Log($"✓ Asset type: {itemTable.GetType().Name}");
        }
        else
        {
            Debug.LogError($"✗ Failed to load CmsItemTable from Cms/CmsItemTable");
            return;
        }
        
        // Test 2: CmsManager.Initialize()
        Debug.Log("\nTest 2: CmsManager.Initialize()...");
        try
        {
            CmsManager.Initialize();
            Debug.Log($"✓ CmsManager initialized successfully");
            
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
        }
        catch (System.Exception e)
        {
            Debug.LogError($"✗ CmsManager.Initialize() failed: {e.Message}");
            Debug.LogError($"Stack trace: {e.StackTrace}");
        }
        
        Debug.Log("=== Test Complete ===");
    }
}
}