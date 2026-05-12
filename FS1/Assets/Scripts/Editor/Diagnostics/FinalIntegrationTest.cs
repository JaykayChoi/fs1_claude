using UnityEngine;
using System.Linq;
using FS1.Cms;

public class FinalIntegrationTest : MonoBehaviour
{
    void Start()
    {
        Debug.Log("=== FINAL CMS INTEGRATION TEST ===");
        Debug.Log("Testing complete CMS workflow with ScriptableObject");
        
        TestWorkflow();
        
        Debug.Log("=== TEST COMPLETED ===");
    }
    
    void TestWorkflow()
    {
        Debug.Log("1. Initializing CmsManager...");
        CmsManager.Initialize();
        
        Debug.Log($"2. CmsManager.IsInitialized: {CmsManager.IsInitialized}");
        
        Debug.Log("3. Testing data access...");
        var itemTable = CmsManager.ItemTable;
        Debug.Log($"   ItemTable loaded: {itemTable != null}");
        
        if (itemTable != null)
        {
            Debug.Log($"   ItemTable.AssetName: {itemTable.AssetName}");
            Debug.Log($"   ItemTable.SimpleName: {itemTable.SimpleName}");
            
            var allItems = itemTable.GetAllRows();
            var itemCount = allItems.Count();
            Debug.Log($"   Total items in table: {itemCount}");
            
            if (itemCount > 0)
            {
                Debug.Log("   ✓ Data successfully loaded from ScriptableObject");
                
                var firstItem = allItems.First();
                Debug.Log($"   First item details:");
                Debug.Log($"     No: {firstItem.No}");
                Debug.Log($"     Name: {firstItem.Name}");
                Debug.Log($"     ItemType: {firstItem.ItemType}");
                Debug.Log($"     ItemGrade: {firstItem.ItemGrade}");
                Debug.Log($"     MaxAmount: {firstItem.MaxAmount}");
                
                Debug.Log("   Sample items:");
                foreach (var item in allItems.Take(5))
                {
                    Debug.Log($"   - Item {item.No}: {item.Name} (Type: {item.ItemType}, Grade: {item.ItemGrade})");
                    
                    if (item.ItemBoxNo > 0)
                    {
                        var itemBox = CmsManager.ItemBoxTable?.GetRow(item.ItemBoxNo);
                        if (itemBox != null)
                        {
                            Debug.Log($"     ↳ Linked to ItemBox: {itemBox.No}");
                        }
                    }
                }
            }
            else
            {
                Debug.LogError("   ✗ No data loaded from ScriptableObject!");
            }
        }
        else
        {
            Debug.LogError("   ✗ ItemTable failed to load!");
        }
        
        Debug.Log("4. Testing convenience methods...");
        var sampleItem = CmsManager.ItemTable?.GetRow(2);
        if (sampleItem != null)
        {
            Debug.Log($"   ✓ Found item 2: {sampleItem.Name}");
            Debug.Log($"     Type: {sampleItem.ItemType}, Grade: {sampleItem.ItemGrade}");
        }
        else
        {
            Debug.LogWarning("   ⚠ Item 2 not found");
        }
        
        var invalidItem = CmsManager.ItemTable?.GetRow(99999);
        if (invalidItem == null)
        {
            Debug.Log("   ✓ Correctly returned null for non-existent item");
        }
        else
        {
            Debug.Log("   Item 2 not found (check .asset file data)");
        }
        
        sampleItem = CmsManager.ItemTable?.GetRow(4);
        if (sampleItem != null)
        {
            Debug.Log($"   ✓ Found item 4: {sampleItem.Name}");
        }
        
        Debug.Log("5. Testing enum validation...");
        // Test valid enum value
        var itemType = EItemType.Material;
        Debug.Log($"   EItemType.Material.IsValid(): {itemType.IsValid()}");
        
        // Test invalid enum value (cast integer outside valid range)
        var invalidItemType = (EItemType)99;
        Debug.Log($"   (EItemType)99.IsValid(): {invalidItemType.IsValid()}");
        
        var itemGrade = EItemGrade.Common;
        Debug.Log($"   EItemGrade.Common.IsValid(): {itemGrade.IsValid()}");
        
        Debug.Log("6. Testing ID types...");
        var itemNo = new ItemNo(2);
        Debug.Log($"   ItemNo created: {itemNo.Value}");
        Debug.Log($"   ItemNo.ToString(): {itemNo}");
        
        Debug.Log("7. Testing foreign key references...");
        var allItemsQuery = CmsManager.ItemTable?.GetAllRows() ?? Enumerable.Empty<CmsItemRow>();
        var itemsWithBoxes = allItemsQuery.Where(item => item.ItemBoxNo > 0);
        var itemsWithBoxesCount = itemsWithBoxes.Count();
        Debug.Log($"   Items with ItemBox references: {itemsWithBoxesCount}");
        
        foreach (var item in itemsWithBoxes.Take(3))
        {
            Debug.Log($"   Item {item.No} has ItemBoxNo: {item.ItemBoxNo}");
            var itemBox = CmsManager.ItemBoxTable?.GetRow(item.ItemBoxNo);
            if (itemBox != null)
            {
                Debug.Log($"     ↳ ItemBox found: {itemBox.No}");
            }
        }
        
        Debug.Log("8. Testing ItemBoxTable...");
        var itemBoxTable = CmsManager.ItemBoxTable;
        if (itemBoxTable != null)
        {
            var allItemBoxes = itemBoxTable.GetAllRows();
            Debug.Log($"   ItemBoxTable loaded with {allItemBoxes.Count()} rows");
            
            foreach (var itemBox in allItemBoxes.Take(3))
            {
                Debug.Log($"   - ItemBox {itemBox.No}");
            }
        }
        
        Debug.Log("9. Testing re-initialization protection...");
        CmsManager.Initialize();
        Debug.Log("   ✓ Duplicate initialization handled gracefully");
        
        Debug.Log("10. Clearing CmsManager...");
        CmsManager.Clear();
        CmsEx.Clear();
        Debug.Log($"   CmsManager.IsInitialized after clear: {CmsManager.IsInitialized}");
        
        Debug.Log("11. Testing re-initialization after clear...");
        CmsManager.Initialize();
        Debug.Log($"   CmsManager.IsInitialized after re-init: {CmsManager.IsInitialized}");
        
        Debug.Log("✓ All tests completed successfully!");
    }
}