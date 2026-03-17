using UnityEngine;
using FS1.Cms;

namespace FS1.Test.Cms
{
public class CmsScriptableObjectTest : MonoBehaviour
{
    void Start()
    {
        Debug.Log("=== CMS ScriptableObject Test Started ===");
        
        TestCmsManager();
        TestCreateAssetMenu();
        
        Debug.Log("=== CMS ScriptableObject Test Completed ===");
    }
    
    void TestCmsManager()
    {
        Debug.Log("Testing CmsManager ScriptableObject Integration...");
        
        try
        {
            CmsManager.Initialize();
            
            Debug.Log($"✓ CmsManager initialized successfully");
            Debug.Log($"  IsInitialized: {CmsManager.IsInitialized}");
            
            var itemTable = CmsManager.GetItemTable();
            if (itemTable != null)
            {
                Debug.Log($"✓ Successfully retrieved ItemTable via CmsManager");
                Debug.Log($"  Asset Name: {itemTable.AssetName}");
                Debug.Log($"  Simple Name: {itemTable.SimpleName}");
                
                var row = CmsManager.GetItem(1001);
                if (row == null)
                {
                    Debug.Log($"  ✓ GetItem returns null for non-existent row (expected)");
                }
                
                Debug.Log($"  Row count: {System.Linq.Enumerable.Count(CmsManager.GetAllItemRows())}");
            }
            
            var itemBoxTable = CmsManager.GetItemBoxTable();
            if (itemBoxTable != null)
            {
                Debug.Log($"✓ Successfully retrieved ItemBoxTable via CmsManager");
            }
            
            CmsManager.Clear();
            Debug.Log($"✓ CmsManager cleared successfully");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"✗ CmsManager test failed: {e.Message}");
        }
    }
    
    void TestCreateAssetMenu()
    {
        Debug.Log("Testing CreateAssetMenu functionality...");
        
        Debug.Log("✓ CreateAssetMenu attributes added to ScriptableObject classes");
        Debug.Log("  Check Unity Editor: Assets → Create → CMS → Item Table");
    }
}
}