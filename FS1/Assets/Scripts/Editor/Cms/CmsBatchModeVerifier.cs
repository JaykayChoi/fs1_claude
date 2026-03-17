using UnityEngine;
using UnityEditor;
using FS1.Cms;
using System.Linq;

namespace FS1.Editor.Cms
{
    public static class CmsBatchModeVerifier
    {
        /// <summary>
        /// Batch mode verification method that uses AssetDatabase (not Resources.Load)
        /// Called from command line after asset creation to verify assets were created correctly
        /// </summary>
        public static void VerifyAssets()
        {
            if (!Application.isBatchMode)
            {
                Debug.LogError("VerifyAssets should only be called in batch mode.");
                return;
            }

            Debug.Log("=== CMS BATCH MODE ASSET VERIFICATION ===");
            Debug.Log("Verifying ScriptableObject assets using AssetDatabase...");
            
            try
            {
                // Use AssetDatabase.LoadAssetAtPath instead of Resources.Load for batch mode
                // This works immediately after AssetDatabase.CreateAsset
                
                // 1. Verify ItemTable asset
                Debug.Log("1. Verifying CmsItemTable asset...");
                var itemTablePath = "Assets/Scripts/Cms/Resources/Cms/CmsItemTable.asset";
                var itemTable = AssetDatabase.LoadAssetAtPath<CmsItemTable>(itemTablePath);
                
                if (itemTable == null)
                {
                    Debug.LogError($"✗ CmsItemTable not found at: {itemTablePath}");
                    EditorApplication.Exit(1);
                    return;
                }
                
                Debug.Log($"   ✓ CmsItemTable asset found at: {itemTablePath}");
                Debug.Log($"   Asset file size: {GetFileSize(itemTablePath)} bytes");
                
                // Initialize and check rows
                itemTable.Initialize();
                var itemRows = itemTable.GetAllRows().ToList();
                Debug.Log($"   ✓ CmsItemTable initialized: {itemRows.Count} rows");
                
                if (itemRows.Count == 0)
                {
                    Debug.LogError("✗ CmsItemTable is empty - CSV parsing or serialization failed");
                    EditorApplication.Exit(1);
                    return;
                }
                
                // 2. Verify ItemBoxTable asset
                Debug.Log("2. Verifying CmsItemBoxTable asset...");
                var itemBoxTablePath = "Assets/Scripts/Cms/Resources/Cms/CmsItemBoxTable.asset";
                var itemBoxTable = AssetDatabase.LoadAssetAtPath<CmsItemBoxTable>(itemBoxTablePath);
                
                if (itemBoxTable == null)
                {
                    Debug.LogError($"✗ CmsItemBoxTable not found at: {itemBoxTablePath}");
                    EditorApplication.Exit(1);
                    return;
                }
                
                Debug.Log($"   ✓ CmsItemBoxTable asset found at: {itemBoxTablePath}");
                Debug.Log($"   Asset file size: {GetFileSize(itemBoxTablePath)} bytes");
                
                // Initialize and check rows
                itemBoxTable.Initialize();
                var itemBoxRows = itemBoxTable.GetAllRows().ToList();
                Debug.Log($"   ✓ CmsItemBoxTable initialized: {itemBoxRows.Count} rows");
                
                // 3. Check specific data
                Debug.Log("3. Checking specific data...");
                var sampleItem = itemTable.GetRow(2);
                if (sampleItem == null)
                {
                    Debug.LogError("✗ Item 2 not found in CmsItemTable");
                    EditorApplication.Exit(1);
                    return;
                }
                Debug.Log($"   ✓ Item 2: {sampleItem.Name} (Type: {sampleItem.ItemType})");
                
                // 4. Verify asset GUIDs are valid (not 0000000000000000f000000000000000)
                Debug.Log("4. Verifying asset GUIDs...");
                var itemTableGuid = AssetDatabase.AssetPathToGUID(itemTablePath);
                var itemBoxTableGuid = AssetDatabase.AssetPathToGUID(itemBoxTablePath);
                
                Debug.Log($"   CmsItemTable GUID: {itemTableGuid}");
                Debug.Log($"   CmsItemBoxTable GUID: {itemBoxTableGuid}");
                
                if (itemTableGuid == "0000000000000000f000000000000000" || 
                    itemBoxTableGuid == "0000000000000000f000000000000000")
                {
                    Debug.LogError("✗ Invalid GUID detected (0000000000000000f000000000000000)");
                    EditorApplication.Exit(1);
                    return;
                }
                
                Debug.Log("   ✓ Asset GUIDs are valid");
                
                // 5. Verify script references are valid (not m_Script: {fileID: 0})
                Debug.Log("5. Verifying script references...");
                var itemTableSerialized = new SerializedObject(itemTable);
                var itemTableScriptProp = itemTableSerialized.FindProperty("m_Script");
                var itemBoxTableSerialized = new SerializedObject(itemBoxTable);
                var itemBoxTableScriptProp = itemBoxTableSerialized.FindProperty("m_Script");
                
                if (itemTableScriptProp == null || itemTableScriptProp.objectReferenceValue == null)
                {
                    Debug.LogError("✗ CmsItemTable has broken script reference (m_Script: {fileID: 0})");
                    EditorApplication.Exit(1);
                    return;
                }
                
                if (itemBoxTableScriptProp == null || itemBoxTableScriptProp.objectReferenceValue == null)
                {
                    Debug.LogError("✗ CmsItemBoxTable has broken script reference (m_Script: {fileID: 0})");
                    EditorApplication.Exit(1);
                    return;
                }
                
                Debug.Log($"   ✓ CmsItemTable script: {itemTableScriptProp.objectReferenceValue.name}");
                Debug.Log($"   ✓ CmsItemBoxTable script: {itemBoxTableScriptProp.objectReferenceValue.name}");
                Debug.Log("   ✓ Script references are valid");
                
                // 6. Test passed
                Debug.Log("=== VERIFICATION SUMMARY ===");
                Debug.Log($"✓ CmsItemTable: {itemRows.Count} rows, {GetFileSize(itemTablePath)} bytes");
                Debug.Log($"✓ CmsItemBoxTable: {itemBoxRows.Count} rows, {GetFileSize(itemBoxTablePath)} bytes");
                Debug.Log($"✓ Asset paths: {itemTablePath}, {itemBoxTablePath}");
                Debug.Log($"✓ Asset GUIDs: {itemTableGuid}, {itemBoxTableGuid}");
                Debug.Log($"✓ Script references: {itemTableScriptProp.objectReferenceValue.name}, {itemBoxTableScriptProp.objectReferenceValue.name}");
                Debug.Log($"✓ Batch mode asset creation validated");
                Debug.Log("=== ALL VERIFICATIONS PASSED ===");
                
                // Exit with success code
                EditorApplication.Exit(0);
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"✗ VERIFICATION FAILED: {ex.Message}");
                Debug.LogError($"Stack trace: {ex.StackTrace}");
                EditorApplication.Exit(1);
            }
        }
        
        private static string GetFileSize(string assetPath)
        {
            var fullPath = System.IO.Path.GetFullPath(assetPath);
            if (System.IO.File.Exists(fullPath))
            {
                var fileInfo = new System.IO.FileInfo(fullPath);
                return fileInfo.Length.ToString("N0");
            }
            return "File not found";
        }
    }
}