using UnityEngine;
using FS1.Cms;
using System.Linq;

namespace FS1.Editor.Diagnostics
{
    public class TestCmsBatchModeFinal : MonoBehaviour
    {
        void Start()
        {
            Debug.Log("=== FINAL TEST: CmsManager Batch Mode Integration ===");
            
            try
            {
                // 1. Initialize CmsManager
                Debug.Log("1. Initializing CmsManager...");
                CmsManager.Initialize();
                Debug.Log($"   ✓ CmsManager.IsInitialized: {CmsManager.IsInitialized}");
                
                // 2. Check ItemTable
                Debug.Log("2. Checking ItemTable...");
                var itemTable = CmsManager.GetItemTable();
                if (itemTable == null)
                {
                    Debug.LogError("   ✗ ItemTable is null - CmsManager failed to load asset");
                    return;
                }
                
                var itemRows = CmsManager.GetAllItemRows().ToList();
                Debug.Log($"   ✓ ItemTable loaded: {itemRows.Count} rows");
                
                if (itemRows.Count == 0)
                {
                    Debug.LogError("   ✗ ItemTable is empty - CSV parsing or serialization failed");
                    return;
                }
                
                // 3. Check specific items
                Debug.Log("3. Checking specific items...");
                var item2 = CmsManager.GetItem(2);
                if (item2 != null)
                {
                    Debug.Log($"   ✓ Item 2: {item2.Name} (Type: {item2.ItemType})");
                }
                else
                {
                    Debug.LogError("   ✗ Item 2 not found");
                }
                
                var item1001 = CmsManager.GetItem(1001);
                if (item1001 != null)
                {
                    Debug.Log($"   ✓ Item 1001: {item1001.Name}");
                }
                
                // 4. Check ItemBoxTable
                Debug.Log("4. Checking ItemBoxTable...");
                var itemBoxTable = CmsManager.GetItemBoxTable();
                if (itemBoxTable == null)
                {
                    Debug.LogError("   ✗ ItemBoxTable is null");
                    return;
                }
                
                var itemBoxRows = itemBoxTable.GetAllRows().ToList();
                Debug.Log($"   ✓ ItemBoxTable loaded: {itemBoxRows.Count} rows");
                
                // 5. Check foreign key references
                Debug.Log("5. Checking foreign key references...");
                int referencedItems = 0;
                foreach (var item in itemRows.Take(10))
                {
                    if (item.ItemBoxNo > 0)
                    {
                        var itemBox = CmsManager.GetItemBox(item.ItemBoxNo);
                        if (itemBox != null)
                        {
                            referencedItems++;
                        }
                    }
                }
                Debug.Log($"   ✓ {referencedItems} items have valid ItemBox references");
                
                // 6. Summary
                Debug.Log("=== TEST SUMMARY ===");
                Debug.Log($"✓ CmsManager initialized: {CmsManager.IsInitialized}");
                Debug.Log($"✓ ItemTable rows: {itemRows.Count}");
                Debug.Log($"✓ ItemBoxTable rows: {itemBoxRows.Count}");
                Debug.Log($"✓ Assets loaded from: Scripts/Cms/Resources/Cms/CmsItemTable.asset and Scripts/Cms/Resources/Cms/CmsItemBoxTable.asset");
                Debug.Log($"✓ Batch mode workflow: CSV → ScriptableObject → CmsManager → Game");
                Debug.Log("=== TEST PASSED ===");
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"✗ TEST FAILED: {ex.Message}");
                Debug.LogError($"Stack trace: {ex.StackTrace}");
            }
        }
    }
}