using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using FS1.Cms;

namespace FS1.Editor.Cms
{
    /// <summary>
    /// Unity Editor tool for importing CSV data into ScriptableObject CMS tables
    /// Similar to Unreal's ImportCmsCommandlet functionality
    /// </summary>
    public static class CmsScriptableObjectImporter
    {
        private const string ResourcesCmsPath = "Assets/Scripts/Cms/Resources/Cms/";
        private const string CsvDataPath = "CmsRawData/"; // CSV files are copied here by cmstool with -output unity
        
        [MenuItem("CMS/Import All CSV to ScriptableObjects")]

        public static void ImportAllCsvToScriptableObjects()
        {
            try
            {
                EditorUtility.DisplayProgressBar("Importing CMS Data", "Starting import...", 0f);
                
                // Create Resources/Cms directory if it doesn't exist
                if (!Directory.Exists(ResourcesCmsPath))
                {
                    Directory.CreateDirectory(ResourcesCmsPath);
                    AssetDatabase.Refresh();
                }
                
                // Import each CMS table
                float progress = 0f;
                float step = 1f / 2f; // Currently 2 tables: Item and ItemBox
                
                // Import Item table
                EditorUtility.DisplayProgressBar("Importing CMS Data", "Importing Item table...", progress);
                ImportCsvToScriptableObject<CmsItemTable, CmsItemRow>("Item", ParseItemRow);
                progress += step;
                
                // Import ItemBox table
                EditorUtility.DisplayProgressBar("Importing CMS Data", "Importing ItemBox table...", progress);
                ImportCsvToScriptableObject<CmsItemBoxTable, CmsItemBoxRow>("ItemBox", ParseItemBoxRow);
                progress += step;
                
                EditorUtility.DisplayProgressBar("Importing CMS Data", "Finalizing...", 1f);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                
                EditorUtility.ClearProgressBar();
                Debug.Log("CMS CSV import completed successfully!");
            }
            catch (Exception ex)
            {
                EditorUtility.ClearProgressBar();
                Debug.LogError($"CMS CSV import failed: {ex.Message}\n{ex.StackTrace}");
                EditorUtility.DisplayDialog("Import Failed", $"CMS CSV import failed: {ex.Message}", "OK");
            }
        }
        
        [MenuItem("CMS/Clear All ScriptableObjects")]
        public static void ClearAllScriptableObjects()
        {
            if (EditorUtility.DisplayDialog("Clear CMS Data", 
                "This will clear all ScriptableObject CMS data. Are you sure?", 
                "Yes", "No"))
            {
                try
                {
                    // Clear Item table
                    var itemTable = AssetDatabase.LoadAssetAtPath<CmsItemTable>($"{ResourcesCmsPath}CmsItemTable.asset");
                    if (itemTable != null)
                    {
                        itemTable.ClearRows();
                        EditorUtility.SetDirty(itemTable);
                    }
                    
                    // Clear ItemBox table
                    var itemBoxTable = AssetDatabase.LoadAssetAtPath<CmsItemBoxTable>($"{ResourcesCmsPath}CmsItemBoxTable.asset");
                    if (itemBoxTable != null)
                    {
                        itemBoxTable.ClearRows();
                        EditorUtility.SetDirty(itemBoxTable);
                    }
                    
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh();
                    
                    Debug.Log("CMS ScriptableObjects cleared successfully!");
                }
                catch (Exception ex)
                {
                    Debug.LogError($"Failed to clear CMS ScriptableObjects: {ex.Message}");
                }
            }
        }
        
        [MenuItem("CMS/Validate CMS Data")]
        public static void ValidateCmsData()
        {
            try
            {
                Debug.Log("Validating CMS data...");
                
                // Check if CSV files exist
                var itemCsvPath = Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "Item.csv"));
                var itemBoxCsvPath = Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "ItemBox.csv"));
                
                if (!File.Exists(itemCsvPath))
                {
                    Debug.LogError($"Item.csv not found at: {itemCsvPath}");
                }
                else
                {
                    Debug.Log($"✓ Item.csv found: {itemCsvPath}");
                }
                
                if (!File.Exists(itemBoxCsvPath))
                {
                    Debug.LogError($"ItemBox.csv not found at: {itemBoxCsvPath}");
                }
                else
                {
                    Debug.Log($"✓ ItemBox.csv found: {itemBoxCsvPath}");
                }
                
                // Check if ScriptableObjects exist
                var itemTable = AssetDatabase.LoadAssetAtPath<CmsItemTable>($"{ResourcesCmsPath}CmsItemTable.asset");
                var itemBoxTable = AssetDatabase.LoadAssetAtPath<CmsItemBoxTable>($"{ResourcesCmsPath}CmsItemBoxTable.asset");
                
                if (itemTable == null)
                {
                    Debug.LogError($"ItemTable.asset not found at: {ResourcesCmsPath}CmsItemTable.asset");
                }
                else
                {
                    Debug.Log($"✓ ItemTable.asset found with {itemTable.GetAllRows().Count()} rows");
                }
                
                if (itemBoxTable == null)
                {
                    Debug.LogError($"ItemBoxTable.asset not found at: {ResourcesCmsPath}CmsItemBoxTable.asset");
                }
                else
                {
                    Debug.Log($"✓ ItemBoxTable.asset found with {itemBoxTable.GetAllRows().Count()} rows");
                }
                
                Debug.Log("CMS data validation completed.");
            }
            catch (Exception ex)
            {
                Debug.LogError($"CMS data validation failed: {ex.Message}");
            }
        }

        [MenuItem("CMS/Fix Script References in Assets")]
        public static void FixScriptReferences()
        {
            try
            {
                Debug.Log("Fixing script references in CMS assets...");
                
                // Fix ItemTable
                var itemTablePath = $"{ResourcesCmsPath}CmsItemTable.asset";
                var itemTable = AssetDatabase.LoadAssetAtPath<CmsItemTable>(itemTablePath);
                if (itemTable != null)
                {
                    // Force re-serialization by marking dirty and saving
                    EditorUtility.SetDirty(itemTable);
                    Debug.Log($"✓ Fixed script reference for CmsItemTable.asset");
                }
                else
                {
                    Debug.LogWarning($"CmsItemTable.asset not found at: {itemTablePath}");
                }
                
                // Fix ItemBoxTable
                var itemBoxTablePath = $"{ResourcesCmsPath}CmsItemBoxTable.asset";
                var itemBoxTable = AssetDatabase.LoadAssetAtPath<CmsItemBoxTable>(itemBoxTablePath);
                if (itemBoxTable != null)
                {
                    // Force re-serialization by marking dirty and saving
                    EditorUtility.SetDirty(itemBoxTable);
                    Debug.Log($"✓ Fixed script reference for CmsItemBoxTable.asset");
                }
                else
                {
                    Debug.LogWarning($"CmsItemBoxTable.asset not found at: {itemBoxTablePath}");
                }
                
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                
                Debug.Log("Script references fixed successfully!");
            }
            catch (Exception ex)
            {
                Debug.LogError($"Failed to fix script references: {ex.Message}\n{ex.StackTrace}");
            }
        }

        [MenuItem("CMS/Fix Script References in Assets (Batch Mode)")]
        public static void FixScriptReferencesBatchMode()
        {
            try
            {
                Debug.Log("[CMS Batch Mode] Fixing script references in CMS assets...");
                
                // Fix ItemTable
                var itemTablePath = $"{ResourcesCmsPath}CmsItemTable.asset";
                
                // Try to load as generic ScriptableObject first (since script reference might be broken)
                var itemTable = AssetDatabase.LoadAssetAtPath<ScriptableObject>(itemTablePath);
                if (itemTable != null)
                {
                    // Fix script reference using SerializedObject
                    // Get MonoScript from class type instead of instance
                    var monoScripts = MonoImporter.GetAllRuntimeMonoScripts();
                    var targetScript = monoScripts.FirstOrDefault(ms => ms.GetClass() == typeof(CmsItemTable));
                    
                    if (targetScript != null)
                    {
                        var serializedObject = new SerializedObject(itemTable);
                        var scriptProperty = serializedObject.FindProperty("m_Script");
                        if (scriptProperty != null)
                        {
                            scriptProperty.objectReferenceValue = targetScript;
                            serializedObject.ApplyModifiedPropertiesWithoutUndo();
                            Debug.Log($"[CMS Batch Mode] ✓ Fixed script reference for CmsItemTable.asset using SerializedObject (GUID: {AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(targetScript))})");
                            
                            // Save the asset
                            AssetDatabase.SaveAssets();
                            AssetDatabase.Refresh();
                            
                            // Now try to load it as the proper type
                            var fixedItemTable = AssetDatabase.LoadAssetAtPath<CmsItemTable>(itemTablePath);
                            if (fixedItemTable != null)
                            {
                                Debug.Log($"[CMS Batch Mode] ✓ Successfully loaded fixed CmsItemTable");
                            }
                            else
                            {
                                Debug.LogWarning($"[CMS Batch Mode] Still cannot load CmsItemTable after fixing script reference");
                            }
                        }
                        else
                        {
                            Debug.LogWarning($"[CMS Batch Mode] Could not find m_Script property in CmsItemTable");
                        }
                    }
                    else
                    {
                        Debug.LogWarning($"[CMS Batch Mode] Could not find MonoScript for CmsItemTable class");
                    }
                }
                else
                {
                    Debug.LogWarning($"[CMS Batch Mode] CmsItemTable.asset not found at: {itemTablePath}");
                }
                
                // Fix ItemBoxTable
                var itemBoxTablePath = $"{ResourcesCmsPath}CmsItemBoxTable.asset";
                
                // Try to load as generic ScriptableObject first (since script reference might be broken)
                var itemBoxTable = AssetDatabase.LoadAssetAtPath<ScriptableObject>(itemBoxTablePath);
                if (itemBoxTable != null)
                {
                    // Fix script reference using SerializedObject
                    // Get MonoScript from class type instead of instance
                    var monoScripts = MonoImporter.GetAllRuntimeMonoScripts();
                    var targetScript = monoScripts.FirstOrDefault(ms => ms.GetClass() == typeof(CmsItemBoxTable));
                    
                    if (targetScript != null)
                    {
                        var serializedObject = new SerializedObject(itemBoxTable);
                        var scriptProperty = serializedObject.FindProperty("m_Script");
                        if (scriptProperty != null)
                        {
                            scriptProperty.objectReferenceValue = targetScript;
                            serializedObject.ApplyModifiedPropertiesWithoutUndo();
                            Debug.Log($"[CMS Batch Mode] ✓ Fixed script reference for CmsItemBoxTable.asset using SerializedObject (GUID: {AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(targetScript))})");
                            
                            // Save the asset
                            AssetDatabase.SaveAssets();
                            AssetDatabase.Refresh();
                            
                            // Now try to load it as the proper type
                            var fixedItemBoxTable = AssetDatabase.LoadAssetAtPath<CmsItemBoxTable>(itemBoxTablePath);
                            if (fixedItemBoxTable != null)
                            {
                                Debug.Log($"[CMS Batch Mode] ✓ Successfully loaded fixed CmsItemBoxTable");
                            }
                            else
                            {
                                Debug.LogWarning($"[CMS Batch Mode] Still cannot load CmsItemBoxTable after fixing script reference");
                            }
                        }
                        else
                        {
                            Debug.LogWarning($"[CMS Batch Mode] Could not find m_Script property in CmsItemBoxTable");
                        }
                    }
                    else
                    {
                        Debug.LogWarning($"[CMS Batch Mode] Could not find MonoScript for CmsItemBoxTable class");
                    }
                }
                else
                {
                    Debug.LogWarning($"[CMS Batch Mode] CmsItemBoxTable.asset not found at: {itemBoxTablePath}");
                }
                
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                
                Debug.Log("[CMS Batch Mode] Script references fixed successfully!");
                
                // Exit with success code
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[CMS Batch Mode] Failed to fix script references: {ex.Message}\n{ex.StackTrace}");
                
                // Exit with error code
                EditorApplication.Exit(1);
            }
        }
        
        /// <summary>
        /// Batch mode compatible method for importing CSV to ScriptableObjects
        /// Called from command line: Unity.exe -batchmode -nographics -quit -executeMethod FS1.Cms.Editor.CmsScriptableObjectImporter.ImportAllCsvBatchMode
        /// </summary>
        public static void ImportAllCsvBatchMode()
        {
            if (!Application.isBatchMode)
            {
                Debug.LogError("ImportAllCsvBatchMode should only be called in batch mode. Use ImportAllCsvToScriptableObjects() in Unity Editor.");
                return;
            }
            
            try
            {
                Debug.Log("[CMS Batch Mode] Starting CSV import to ScriptableObjects...");
                
                // Create Resources/Cms directory if it doesn't exist
                if (!Directory.Exists(ResourcesCmsPath))
                {
                    Directory.CreateDirectory(ResourcesCmsPath);
                    AssetDatabase.Refresh();
                    Debug.Log($"[CMS Batch Mode] Created directory: {ResourcesCmsPath}");
                }
                
                // Import each CMS table
                Debug.Log("[CMS Batch Mode] Importing Item table...");
                ImportCsvToScriptableObjectBatchMode<CmsItemTable, CmsItemRow>("Item", ParseItemRow);
                
                Debug.Log("[CMS Batch Mode] Importing ItemBox table...");
                ImportCsvToScriptableObjectBatchMode<CmsItemBoxTable, CmsItemBoxRow>("ItemBox", ParseItemBoxRow);
                
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                
                Debug.Log("[CMS Batch Mode] CSV import completed successfully!");
                
                // Exit with success code
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[CMS Batch Mode] Import failed: {ex.Message}\n{ex.StackTrace}");
                
                // Exit with error code
                EditorApplication.Exit(1);
            }
        }
        
        private static void ImportCsvToScriptableObjectBatchMode<TTable, TRow>(string tableName, Func<string[], TRow> parseRowFunc)
            where TTable : ScriptableObject
            where TRow : class
        {
            Debug.Log($"[CMS Batch Mode] Starting import for {tableName}");
            
            var csvFilePath = Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, $"{tableName}.csv"));
            Debug.Log($"[CMS Batch Mode] CSV path: {csvFilePath}");
            
            if (!File.Exists(csvFilePath))
            {
                Debug.LogError($"[CMS Batch Mode] CSV file not found: {csvFilePath}");
                throw new FileNotFoundException($"CSV file not found: {csvFilePath}");
            }
            
            // Load or create ScriptableObject
            // CmsManager expects assets named "CmsItemTable" and "CmsItemBoxTable"
            var assetPath = $"{ResourcesCmsPath}Cms{tableName}Table.asset";
            Debug.Log($"[CMS Batch Mode] Asset path: {assetPath}");
            
            var table = AssetDatabase.LoadAssetAtPath<TTable>(assetPath);
            
            if (table == null)
            {
                Debug.Log($"[CMS Batch Mode] Creating new ScriptableObject instance");
                table = ScriptableObject.CreateInstance<TTable>();
                
                // CRITICAL FIX: Manually inject the script reference using SerializedObject
                // This ensures m_Script field gets proper fileID in batch mode
                var monoScript = MonoScript.FromScriptableObject(table);
                if (monoScript == null)
                {
                    Debug.LogError($"[CMS Batch Mode] Could not find MonoScript for type {typeof(TTable)}");
                    throw new InvalidOperationException($"MonoScript not found for {typeof(TTable)}");
                }
                
                // Force-set the m_Script property using SerializedObject
                var serializedObject = new SerializedObject(table);
                var scriptProperty = serializedObject.FindProperty("m_Script");
                if (scriptProperty != null)
                {
                    scriptProperty.objectReferenceValue = monoScript;
                    serializedObject.ApplyModifiedPropertiesWithoutUndo();
                    Debug.Log($"[CMS Batch Mode] Set m_Script reference: {monoScript.name}");
                }
                
                AssetDatabase.CreateAsset(table, assetPath);
                Debug.Log($"[CMS Batch Mode] Created new ScriptableObject: {assetPath}");
            }
            else
            {
                Debug.Log($"[CMS Batch Mode] Loaded existing ScriptableObject");
                
                // Even for existing assets, ensure script reference is valid
                var serializedObject = new SerializedObject(table);
                var scriptProperty = serializedObject.FindProperty("m_Script");
                if (scriptProperty != null && scriptProperty.objectReferenceValue == null)
                {
                    var monoScript = MonoScript.FromScriptableObject(table);
                    if (monoScript != null)
                    {
                        scriptProperty.objectReferenceValue = monoScript;
                        serializedObject.ApplyModifiedPropertiesWithoutUndo();
                        Debug.Log($"[CMS Batch Mode] Fixed missing m_Script reference for existing asset");
                    }
                }
            }
            
            // Use the public editor methods to add rows (AddRow and ClearRows are marked with #if UNITY_EDITOR)
            // These methods properly mark the object as dirty with EditorUtility.SetDirty(this)
            
            // Get the ClearRows method
            var clearRowsMethod = table.GetType().GetMethod("ClearRows", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (clearRowsMethod == null)
            {
                Debug.LogError($"[CMS Batch Mode] Could not find ClearRows method in {tableName}Table");
                return;
            }
            
            // Get the AddRow method
            var addRowMethod = table.GetType().GetMethod("AddRow", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (addRowMethod == null)
            {
                Debug.LogError($"[CMS Batch Mode] Could not find AddRow method in {tableName}Table");
                return;
            }
            
            Debug.Log($"[CMS Batch Mode] Found ClearRows and AddRow methods");
            
            // Clear existing rows using the ClearRows method
            clearRowsMethod.Invoke(table, null);
            
            // Read CSV file and handle Byte Order Mark (BOM) which can interfere with parsing
            var csvBytes = File.ReadAllBytes(csvFilePath);
            var csvText = "";
            
            // Check for UTF-8 BOM (EF BB BF)
            if (csvBytes.Length >= 3 && csvBytes[0] == 0xEF && csvBytes[1] == 0xBB && csvBytes[2] == 0xBF)
            {
                csvText = Encoding.UTF8.GetString(csvBytes, 3, csvBytes.Length - 3);
                Debug.Log($"[CMS Batch Mode] Removed UTF-8 BOM (EF BB BF)");
            }
            else
            {
                csvText = File.ReadAllText(csvFilePath);
            }
            
            Debug.Log($"[CMS Batch Mode] Read CSV file, length: {csvText.Length}, first 10 chars: '{csvText.Substring(0, Math.Min(10, csvText.Length))}'");
            
            var lines = csvText.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
            Debug.Log($"[CMS Batch Mode] Split into {lines.Length} lines");
            
            if (lines.Length <= 1) // Header + at least one data row
            {
                Debug.LogWarning($"[CMS Batch Mode] CSV file is empty or has only header: {csvFilePath}");
                return;
            }
            
            var header = lines[0].Split(',');
            Debug.Log($"[CMS Batch Mode] Header has {header.Length} columns: {string.Join(", ", header.Take(5))}...");
            
            var rowCount = 0;
            
            for (int i = 1; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i]))
                    continue;
                    
                var values = ParseCsvLine(lines[i]);
                if (values.Length != header.Length)
                {
                    Debug.LogWarning($"[CMS Batch Mode] Row {i} has {values.Length} values, expected {header.Length}. Skipping.");
                    continue;
                }
                
                    try
                    {
                        var row = parseRowFunc(values);
                        if (row != null)
                        {
                            // Add row using the AddRow method (which calls EditorUtility.SetDirty)
                            addRowMethod.Invoke(table, new object[] { row });
                            rowCount++;
                            
                            if (rowCount <= 3)
                            {
                                Debug.Log($"[CMS Batch Mode] Parsed row {i}: {string.Join(", ", values.Take(3))}...");
                            }
                            
                            // Debug: Log first row details
                            if (rowCount == 1)
                            {
                                Debug.Log($"[CMS Batch Mode] First row type: {row.GetType().Name}, No: {GetRowNo(row)}");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[CMS Batch Mode] Failed to parse row {i}: {ex.Message}");
                        Debug.LogWarning($"[CMS Batch Mode] Row data: {lines[i]}");
                        Debug.LogWarning($"[CMS Batch Mode] Exception: {ex}");
                    }
            }
            
            // Mark as dirty (AddRow already does this, but we do it again to be safe)
            EditorUtility.SetDirty(table);
            
            Debug.Log($"[CMS Batch Mode] Imported {rowCount} rows to {tableName}Table from {csvFilePath}");
            
            // In batch mode, we need to save and refresh to ensure assets are available for loading
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }
        
        private static void ImportCsvToScriptableObject<TTable, TRow>(string tableName, Func<string[], TRow> parseRowFunc)
            where TTable : ScriptableObject
            where TRow : class
        {
            var csvFilePath = Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, $"{tableName}.csv"));
            
            if (!File.Exists(csvFilePath))
            {
                Debug.LogWarning($"CSV file not found: {csvFilePath}");
                return;
            }
            
            // Load or create ScriptableObject
            var assetPath = $"{ResourcesCmsPath}Cms{tableName}Table.asset";
            var table = AssetDatabase.LoadAssetAtPath<TTable>(assetPath);
            
            if (table == null)
            {
                table = ScriptableObject.CreateInstance<TTable>();
                AssetDatabase.CreateAsset(table, assetPath);
                Debug.Log($"Created new ScriptableObject: {assetPath}");
            }
            
            // Use the public editor methods to add rows (AddRow and ClearRows are marked with #if UNITY_EDITOR)
            // These methods properly mark the object as dirty with EditorUtility.SetDirty(this)
            
            // Get the ClearRows method
            var clearRowsMethod = table.GetType().GetMethod("ClearRows", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (clearRowsMethod == null)
            {
                Debug.LogError($"Could not find ClearRows method in {tableName}Table");
                return;
            }
            
            // Get the AddRow method
            var addRowMethod = table.GetType().GetMethod("AddRow", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (addRowMethod == null)
            {
                Debug.LogError($"Could not find AddRow method in {tableName}Table");
                return;
            }
            
            // Clear existing rows using the ClearRows method
            clearRowsMethod.Invoke(table, null);
            
            // Read CSV file and handle Byte Order Mark (BOM)
            string csvText = File.ReadAllText(csvFilePath);

            if (csvText.StartsWith("\uFEFF"))  // UTF-8 BOM character
            {
                csvText = csvText.Substring(1);
            }
            var lines = csvText.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
            if (lines.Length <= 1) // Header + at least one data row
            {
                Debug.LogWarning($"CSV file is empty or has only header: {csvFilePath}");
                return;
            }
            
            var header = lines[0].Split(',');
            var rowCount = 0;
            
            for (int i = 1; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i]))
                    continue;
                    
                var values = ParseCsvLine(lines[i]);
                if (values.Length != header.Length)
                {
                    Debug.LogWarning($"Row {i} has {values.Length} values, expected {header.Length}. Skipping.");
                    continue;
                }
                
                try
                {
                    var row = parseRowFunc(values);
                    if (row != null)
                    {
                        // Add row using the AddRow method (which calls EditorUtility.SetDirty)
                        addRowMethod.Invoke(table, new object[] { row });
                        rowCount++;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"Failed to parse row {i}: {ex.Message}");
                }
            }
            
            // Mark as dirty (AddRow already does this, but we do it again to be safe)
            EditorUtility.SetDirty(table);
            
            Debug.Log($"Imported {rowCount} rows to {tableName}Table from {csvFilePath}");
        }
        
        private static string[] ParseCsvLine(string line)
        {
            var result = new List<string>();
            var inQuotes = false;
            var currentValue = "";
            
            for (int i = 0; i < line.Length; i++)
            {
                var c = line[i];
                
                if (c == '"')
                {
                    if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                    {
                        // Escaped quote
                        currentValue += '"';
                        i++; // Skip next quote
                    }
                    else
                    {
                        inQuotes = !inQuotes;
                    }
                }
                else if (c == ',' && !inQuotes)
                {
                    result.Add(currentValue);
                    currentValue = "";
                }
                else
                {
                    currentValue += c;
                }
            }
            
            result.Add(currentValue); // Add last value
            return result.ToArray();
        }
        
        private static CmsItemRow ParseItemRow(string[] values)
        {
            // Item.csv format: OID,No,ItemType,UiInfoType,InventoryCategory,ItemGrade,Name,MaxAmount,Image,ImageSub,Broadcasting,HideOnRewardPopup,UseNotDropInfo,DropPrefabName,DropPrefabSkin,ItemBoxNo
            var row = new CmsItemRow
            {
                No = ParseInt(values[1]),
                ItemType = ParseEnum<EItemType>(values[2]),
                UiInfoType = ParseEnum<EUiInfoType>(values[3]),
                InventoryCategory = ParseEnum<EInventoryCategory>(values[4]),
                ItemGrade = ParseEnum<EItemGrade>(values[5]),
                Name = values[6],
                MaxAmount = ParseLong(values[7]),
                Image = values[8],
                ImageSub = values[9],
                Broadcasting = ParseBool(values[10]),
                HideOnRewardPopup = ParseBool(values[11]),
                UseNotDropInfo = ParseBool(values[12]),
                DropPrefabName = values[13],
                DropPrefabSkin = values[14],
                ItemBoxNo = ParseInt(values[15])
            };
            
            return row;
        }
        
        private static CmsItemBoxRow ParseItemBoxRow(string[] values)
        {
            // ItemBox.csv format: OID,No,ExchangeRatio,ExchangeItemNo
            var row = new CmsItemBoxRow
            {
                No = ParseInt(values[1]),
                ExchangeRatio = ParseInt(values[2]),
                ExchangeItemNo = ParseIntList(values[3])
            };
            
            return row;
        }
        
        private static int ParseInt(string value)
        {
            if (string.IsNullOrEmpty(value))
                return 0;
                
            if (int.TryParse(value, out int result))
                return result;
                
            return 0;
        }
        
        private static long ParseLong(string value)
        {
            if (string.IsNullOrEmpty(value))
                return 0;
                
            if (long.TryParse(value, out long result))
                return result;
                
            return 0;
        }
        
        private static bool ParseBool(string value)
        {
            if (string.IsNullOrEmpty(value))
                return false;
                
            value = value.ToLower();
            return value == "true" || value == "1" || value == "yes";
        }
        
        private static T ParseEnum<T>(string value) where T : struct, Enum
        {
            if (string.IsNullOrEmpty(value))
                return default;
                
            if (Enum.TryParse<T>(value, out T result))
                return result;
                
            return default;
        }
        
        private static List<int> ParseIntList(string value)
        {
            var result = new List<int>();
            
            if (string.IsNullOrEmpty(value))
                return result;
                
            // CSV format: "(51506,51507,51508)" - remove parentheses and split by comma
            value = value.Trim('(', ')', ' ', '"');
            if (string.IsNullOrEmpty(value))
                return result;
                
            var parts = value.Split(',');
            foreach (var part in parts)
            {
                if (int.TryParse(part.Trim(), out int num))
                {
                    result.Add(num);
                }
            }
            
            return result;
        }
        
        private static string GetRowNo(object row)
        {
            try
            {
                var noProperty = row.GetType().GetProperty("No");
                if (noProperty != null)
                {
                    return noProperty.GetValue(row)?.ToString() ?? "null";
                }
                
                var noField = row.GetType().GetField("No");
                if (noField != null)
                {
                    return noField.GetValue(row)?.ToString() ?? "null";
                }
                
                return "No property/field not found";
            }
            catch (Exception ex)
            {
                return $"Error: {ex.Message}";
            }
        }
    }
}