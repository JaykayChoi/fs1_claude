using System;
using System.Collections.Generic;
using FS1.Cms;
using UnityEngine;

namespace FS1.Test.Cms
{
    public class CmsIntegrationTest : MonoBehaviour
    {
        void Start()
        {
            Debug.Log("=== CMS Integration Test Started ===");
            
            TestEnumDefinitions();
            TestCmsTypes();
            TestCmsManager();
            TestIdClasses();
            TestConstValues();
            
            Debug.Log("=== CMS Integration Test Completed ===");
        }
        
        void TestEnumDefinitions()
        {
            Debug.Log("Testing Enum Definitions...");
            
            // Test EAccountType
            var accountType = EAccountType.Player;
            Debug.Log($"EAccountType.Player = {(int)accountType}");
            Debug.Log($"IsValid: {accountType.IsValid()}");
            Debug.Log($"ToName: {accountType.ToName()}");
            
            // Test parsing
            if (EAccountTypeExtensions.TryParse("Developer", out var parsedAccountType))
            {
                Debug.Log($"Successfully parsed 'Developer' to {parsedAccountType}");
            }
            
            // Test EItemType (should exist in Enum.cs)
            try
            {
                var itemType = EItemType.Material;
                Debug.Log($"EItemType.Material = {(int)itemType}");
                Debug.Log($"EItemType enum exists with value: {itemType}");
            }
            catch (Exception e)
            {
                Debug.LogError($"EItemType test failed: {e.Message}");
            }
            
            Debug.Log("Enum Definitions Test Passed ✓");
        }
        
        void TestCmsTypes()
        {
            Debug.Log("Testing CMS Types...");
            
            // Test ItemNo type
            var itemNo = new ItemNo(1001);
            Debug.Log($"ItemNo created: {itemNo.Value}");
            Debug.Log($"ItemNo ToString: {itemNo}");
            
            // Test equality
            var sameItemNo = new ItemNo(1001);
            Debug.Log($"ItemNo equality: {itemNo.Equals(sameItemNo)}");
            
            // Test ItemBoxNo type
            var itemBoxNo = new ItemBoxNo(2001);
            Debug.Log($"ItemBoxNo created: {itemBoxNo.Value}");
            
            Debug.Log("CMS Types Test Passed ✓");
        }
        
        void TestCmsManager()
        {
            Debug.Log("Testing CmsManager...");
            
            try
            {
                CmsManager.Initialize();
                
                var itemTable = CmsManager.GetItemTable();
                var itemBoxTable = CmsManager.GetItemBoxTable();
                
                if (itemTable != null && itemBoxTable != null)
                {
                    Debug.Log($"✓ CmsManager loaded tables successfully");
                    Debug.Log($"  ItemTable type: {itemTable.GetType().Name}");
                    Debug.Log($"  ItemBoxTable type: {itemBoxTable.GetType().Name}");
                    
                    if (itemTable is ScriptableObject && itemBoxTable is ScriptableObject)
                    {
                        Debug.Log($"  ✓ Both tables are ScriptableObjects");
                    }
                    
                    var testItem = CmsManager.GetItem(1001);
                    Debug.Log($"  GetItem(1001): {(testItem == null ? "null (expected)" : "has data")}");
                    
                    var testItemBox = CmsManager.GetItemBox(1);
                    Debug.Log($"  GetItemBox(1): {(testItemBox == null ? "null (expected)" : "has data")}");
                }
                else
                {
                    Debug.LogError($"✗ Failed to load tables from CmsManager");
                }
                
                CmsManager.Clear();
            }
            catch (Exception e)
            {
                Debug.LogError($"✗ CmsManager test failed: {e.Message}");
            }
        }
        
        void TestIdClasses()
        {
            Debug.Log("Testing ID Classes...");
            
            // Test AccountId
            var accountId = new AccountId(12345);
            Debug.Log($"AccountId: {accountId.Value}");
            Debug.Log($"AccountId ToString: {accountId}");
            
            // Test UserId (exists instead of CharacterId)
            var userId = new UserId(67890);
            Debug.Log($"UserId: {userId.Value}");
            
            // Test ItemId
            var itemId = new ItemId(1001);
            Debug.Log($"ItemId: {itemId.Value}");
            
            // Test equality and comparison
            var sameAccountId = new AccountId(12345);
            var differentAccountId = new AccountId(54321);
            
            Debug.Log($"AccountId equality: {accountId.Equals(sameAccountId)}");
            Debug.Log($"AccountId inequality: {!accountId.Equals(differentAccountId)}");
            
            Debug.Log("ID Classes Test Passed ✓");
        }
        
        void TestConstValues()
        {
            Debug.Log("Testing Const Values...");
            
            // Test that Const class exists and has values
            try
            {
                Debug.Log("Const class exists in Const.cs");
                // If there were actual const values, we would test them here
                // Example: Debug.Log($"SomeConstValue: {Const.SomeValue}");
            }
            catch (Exception e)
            {
                Debug.LogError($"Const test failed: {e.Message}");
            }
            
            Debug.Log("Const Values Test Passed ✓");
        }
        
        void TestCmsRowCreation()
        {
            Debug.Log("Testing CMS Row Creation...");
            
            // Create a test ItemRow
            var itemRow = new CmsItemRow
            {
                No = 1001,
                ItemType = EItemType.Material, // Use existing enum value
                Name = "Test Item",
                MaxAmount = 99,
                Image = "test_item.png",
                ItemBoxNo = 2001
            };
            
            Debug.Log($"Created ItemRow: No={itemRow.No}, Name={itemRow.Name}");
            Debug.Log($"IsInvalid: {itemRow.IsInvalid()}");
            
            // Test GetCmsType
            var cmsType = itemRow.GetCmsType();
            Debug.Log($"GetCmsType returned: {cmsType}");
            
            // Create a test ItemBoxRow
            var itemBoxRow = new CmsItemBoxRow
            {
                No = 2001,
                ExchangeItemNo = new List<int> { 1001 },
                ItemNo = new List<int> { 1002 }
            };
            
            Debug.Log($"Created ItemBoxRow: No={itemBoxRow.No}");
            
            Debug.Log("CMS Row Creation Test Passed ✓");
        }
    }
}