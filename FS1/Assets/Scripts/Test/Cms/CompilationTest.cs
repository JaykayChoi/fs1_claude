using UnityEngine;
using FS1.Cms;

namespace FS1.Test.Cms
{
public class CompilationTest : MonoBehaviour
{
    void Start()
    {
        Debug.Log("=== CMS Compilation Test Started ===");
        
        TestCmsManagerBasics();
        TestEnums();
        TestIdTypes();
        TestConstants();
        
        Debug.Log("=== CMS Compilation Test Completed ===");
    }
    
    void TestCmsManagerBasics()
    {
        Debug.Log("Testing CmsManager basics...");
        
        Debug.Log($"CmsManager.IsInitialized: {CmsManager.IsInitialized}");
        
        CmsManager.Initialize();
        Debug.Log($"✓ CmsManager.Initialize() called");
        
        var itemTable = CmsManager.GetItemTable();
        Debug.Log($"✓ CmsManager.GetItemTable() returned: {itemTable != null}");
        
        var itemBoxTable = CmsManager.GetItemBoxTable();
        Debug.Log($"✓ CmsManager.GetItemBoxTable() returned: {itemBoxTable != null}");
        
        var item = CmsManager.GetItem(1001);
        Debug.Log($"✓ CmsManager.GetItem(1001) returned: {item != null}");
        
        var allItems = CmsManager.GetAllItemRows();
        Debug.Log($"✓ CmsManager.GetAllItemRows() returned: {allItems != null}");
        
        var containsItem = CmsManager.ContainsItem(1001);
        Debug.Log($"✓ CmsManager.ContainsItem(1001) returned: {containsItem}");
        
        if (item != null)
        {
            Debug.Log($"✓ Item retrieved successfully");
        }
        
        CmsManager.Clear();
        Debug.Log($"✓ CmsManager.Clear() called");
    }
    
    void TestEnums()
    {
        Debug.Log("Testing Enums...");
        
        var itemType = EItemType.Material;
        Debug.Log($"✓ EItemType.Material value: {itemType}");
        
        var uiInfoType = EUiInfoType.None;
        Debug.Log($"✓ EUiInfoType.None value: {uiInfoType}");
        
        var inventoryCategory = EInventoryCategory.Item;
        Debug.Log($"✓ EInventoryCategory.Item value: {inventoryCategory}");
        
        var itemGrade = EItemGrade.Common;
        Debug.Log($"✓ EItemGrade.Common value: {itemGrade}");
        
        Debug.Log($"✓ EItemType.Material.IsValid(): {itemType.IsValid()}");
    }
    
    void TestIdTypes()
    {
        Debug.Log("Testing ID Types...");
        
        var itemNo = new ItemNo(1001);
        Debug.Log($"✓ ItemNo created: {itemNo.Value}");
        
        var itemBoxNo = new ItemBoxNo(2001);
        Debug.Log($"✓ ItemBoxNo created: {itemBoxNo.Value}");
        
        int itemNoValue = itemNo;
        Debug.Log($"✓ ItemNo implicit conversion to int: {itemNoValue}");
        
        var itemNo2 = new ItemNo(1001);
        Debug.Log($"✓ ItemNo equality: {itemNo == itemNo2}");
    }
    
    void TestConstants()
    {
        Debug.Log("Testing Constants...");
        
        Debug.Log($"✓ ChatSendCooltimeMsec.Value: {ChatSendCooltimeMsec.Value}");
        Debug.Log($"✓ NicknameMinLength.Value: {NicknameMinLength.Value}");
        Debug.Log($"✓ NicknameMaxLength.Value: {NicknameMaxLength.Value}");
    }
}
}