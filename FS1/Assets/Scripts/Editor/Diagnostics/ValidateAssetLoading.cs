using UnityEngine;
using FS1.Cms;
using System.Linq;

public class ValidateAssetLoading : MonoBehaviour
{
    void Start()
    {
        Debug.Log("=== Validating Asset Loading ===");
        
        // Test 1: Direct Resources.Load — legacy diagnostic; Resources.LoadAll/Load no longer
        // finds CMS tables since they were relocated outside Resources/.
        Debug.Log("Test 1: Direct Resources.Load<CmsItemTable>...");
        var itemTable = Resources.Load<CmsItemTable>("Cms/CmsItemTable");
        if (itemTable != null)
        {
            Debug.Log($"✓ Direct load successful: {itemTable.name}");
            Debug.Log($"✓ Asset path: {UnityEditor.AssetDatabase.GetAssetPath(itemTable)}");
        }
        else
        {
            Debug.LogError($"✗ Failed to load CmsItemTable from Cms/CmsItemTable");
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
        }
        catch (System.Exception e)
        {
            Debug.LogError($"✗ CmsManager.Initialize() failed: {e.Message}");
            Debug.LogError($"Stack trace: {e.StackTrace}");
        }
        
        Debug.Log("=== Validation Complete ===");
    }
}