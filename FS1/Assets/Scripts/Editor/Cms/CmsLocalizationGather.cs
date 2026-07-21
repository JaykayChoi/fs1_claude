// AUTO-GENERATED — DO NOT EDIT MANUALLY
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Tables;
using FS1.Cms;

namespace FS1.Editor.Cms
{
    public static class CmsLocalizationGather
    {
        private const string CsvDataPath = "Editor/CmsRawData/";
        private const string CmsTableName = "CMS";
        private const string ExportCsvPath = "Assets/Localization/translation-export.csv";

        [MenuItem("Localization/1. Gather KO from CMS & Export CSV")]
        public static void GatherAndExport() => GatherInternal(showDialogOnError: true);

        // Batch-mode entry point invoked from runner pipeline.
        public static void GatherAndExportBatchMode()
        {
            try
            {
                Debug.Log("[Localization Batch] Starting gather...");
                GatherInternal(showDialogOnError: false);
                Debug.Log("[Localization Batch] Gather complete.");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Localization Batch] Failed: {ex.Message}\n{ex.StackTrace}");
                throw;
            }
        }

        private static void GatherInternal(bool showDialogOnError)
        {
            var csvDir = Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath));
            if (!Directory.Exists(csvDir))
            {
                ReportError(showDialogOnError,
                    $"CMS CSV not found at '{csvDir}'.\nRun 'CMS > Import All CSV' first.");
                return;
            }

            var collection = LocalizationEditorSettings.GetStringTableCollection(CmsTableName);
            if (collection == null)
            {
                ReportError(showDialogOnError,
                    $"StringTableCollection '{CmsTableName}' not found.\n" +
                    "Create it via Window > Asset Management > Localization Tables.");
                return;
            }

            var koTable = collection.GetTable(new LocaleIdentifier("ko")) as StringTable;
            var enTable = collection.GetTable(new LocaleIdentifier("en")) as StringTable;
            if (koTable == null || enTable == null)
            {
                ReportError(showDialogOnError, "KO or EN StringTable not found in CMS collection.");
                return;
            }

            // Phase 1: collect (key, ko_text) from all CMS CSVs
            var gathered = new List<(string key, string ko)>();

            // Single text fields (type: text)
            
            GatherSingleField(
                Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "ChatCategory.csv")),
                gathered, rowNo => $"chat_category_{rowNo}_name", "Name");
            GatherSingleField(
                Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "Dialogue.csv")),
                gathered, rowNo => $"dialogue_{rowNo}_content", "Content");
            GatherSingleField(
                Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "Item.csv")),
                gathered, rowNo => $"item_{rowNo}_name", "Name");
            GatherSingleField(
                Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "Item.csv")),
                gathered, rowNo => $"item_{rowNo}_description_text", "DescriptionText");
            GatherSingleField(
                Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "Item.csv")),
                gathered, rowNo => $"item_{rowNo}_tooltip_name_text", "TooltipNameText");
            GatherSingleField(
                Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "Item.csv")),
                gathered, rowNo => $"item_{rowNo}_tooltip_description_text", "TooltipDescriptionText");
            GatherSingleField(
                Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "Item.csv")),
                gathered, rowNo => $"item_{rowNo}_broadcasting_text", "BroadcastingText");
            GatherSingleField(
                Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "Mail.csv")),
                gathered, rowNo => $"mail_{rowNo}_title", "Title");
            GatherSingleField(
                Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "Mail.csv")),
                gathered, rowNo => $"mail_{rowNo}_body", "Body");
            GatherSingleField(
                Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "Mail.csv")),
                gathered, rowNo => $"mail_{rowNo}_sender_name", "SenderName");
            GatherSingleField(
                Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "MainQuest.csv")),
                gathered, rowNo => $"main_quest_{rowNo}_desc", "Desc");
            GatherSingleField(
                Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "Port.csv")),
                gathered, rowNo => $"port_{rowNo}_name", "Name");
            GatherSingleField(
                Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "Port.csv")),
                gathered, rowNo => $"port_{rowNo}_native_nation_name", "NativeNationName");
            GatherSingleField(
                Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "Region.csv")),
                gathered, rowNo => $"region_{rowNo}_name", "Name");
            GatherSingleField(
                Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "Ship.csv")),
                gathered, rowNo => $"ship_{rowNo}_name", "Name");

            // Array text fields (type: text.array) — each item gets its own entry
            
            GatherArrayField(
                Path.GetFullPath(Path.Combine(Application.dataPath, CsvDataPath, "EnumText.csv")),
                gathered, (rowNo, idx) => $"enum_text_{rowNo}_texts_{idx}", "Texts");

            // Phase 2: apply to KO StringTable; clear EN entry whenever KO text changed
            int newCount = 0, changedCount = 0, unchangedCount = 0;
            foreach (var (key, koText) in gathered)
            {
                var koEntry = koTable.GetEntry(key);
                if (koEntry == null)
                {
                    koTable.AddEntry(key, koText);
                    newCount++;
                }
                else if (koEntry.Value != koText)
                {
                    koEntry.Value = koText;
                    var enEntry = enTable.GetEntry(key);
                    if (enEntry != null) enEntry.Value = string.Empty;
                    changedCount++;
                }
                else
                {
                    unchangedCount++;
                }
            }

            // Phase 3: export CSV (preserves existing EN values)
            var csvRows = new List<(string key, string ko, string en)>();
            foreach (var (key, koText) in gathered)
            {
                var enEntry = enTable.GetEntry(key);
                csvRows.Add((key, koText, enEntry?.Value ?? string.Empty));
            }
            ExportCsv(csvRows, ExportCsvPath);

            EditorUtility.SetDirty(koTable);
            EditorUtility.SetDirty(enTable);
            EditorUtility.SetDirty(collection.SharedData);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Localization] Gathered {gathered.Count} entries (new={newCount}, ko_changed={changedCount}, unchanged={unchangedCount}). CSV: {ExportCsvPath}");
        }

        [MenuItem("Localization/2. Import EN Translation from CSV")]
        public static void ImportEnTranslation()
        {
            if (!File.Exists(ExportCsvPath))
            {
                EditorUtility.DisplayDialog("Import Error",
                    $"Translation CSV not found: {ExportCsvPath}\n\nRun 'Gather KO' first.", "OK");
                return;
            }

            var collection = LocalizationEditorSettings.GetStringTableCollection(CmsTableName);
            var enTable = collection?.GetTable(new LocaleIdentifier("en")) as StringTable;
            if (enTable == null)
            {
                EditorUtility.DisplayDialog("Import Error", "EN StringTable not found.", "OK");
                return;
            }

            int updated = 0, skipped = 0;
            var lines = File.ReadAllLines(ExportCsvPath, Encoding.UTF8);
            for (int i = 1; i < lines.Length; i++) // skip header
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                var cols = CmsScriptableObjectImporter.ParseCsvLine(lines[i]);
                if (cols.Length < 3) continue;
                var key = cols[0].Trim();
                var enText = cols[2];
                if (string.IsNullOrEmpty(enText)) { skipped++; continue; }

                var existing = enTable.GetEntry(key);
                if (existing == null)
                    enTable.AddEntry(key, enText);
                else
                    existing.Value = enText;
                updated++;
            }

            EditorUtility.SetDirty(enTable);
            EditorUtility.SetDirty(collection.SharedData);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Localization] EN import complete. Updated: {updated}, Skipped (empty): {skipped}");
        }

        private static void GatherSingleField(string csvPath, List<(string, string)> output,
            Func<int, string> keyGen, string columnName)
        {
            var headers = ReadCsvHeaders(csvPath, out var lines);
            if (headers == null) return;
            int colIdx = FindColumn(headers, columnName);
            int noIdx = FindColumn(headers, "No");
            if (colIdx < 0 || noIdx < 0) return;

            for (int i = 1; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                var cols = CmsScriptableObjectImporter.ParseCsvLine(lines[i]);
                if (cols.Length <= Math.Max(colIdx, noIdx)) continue;
                if (!int.TryParse(cols[noIdx], out var no)) continue;
                output.Add((keyGen(no), cols[colIdx]));
            }
        }

        private static void GatherArrayField(string csvPath, List<(string, string)> output,
            Func<int, int, string> keyGen, string columnName)
        {
            var headers = ReadCsvHeaders(csvPath, out var lines);
            if (headers == null) return;
            int colIdx = FindColumn(headers, columnName);
            int noIdx = FindColumn(headers, "No");
            if (colIdx < 0 || noIdx < 0) return;

            for (int i = 1; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                var cols = CmsScriptableObjectImporter.ParseCsvLine(lines[i]);
                if (cols.Length <= Math.Max(colIdx, noIdx)) continue;
                if (!int.TryParse(cols[noIdx], out var no)) continue;

                var items = CmsScriptableObjectImporter.ParseStringList(cols[colIdx]);
                for (int j = 0; j < items.Count; j++)
                    output.Add((keyGen(no, j), items[j]));
            }
        }

        private static string[] ReadCsvHeaders(string csvPath, out string[] lines)
        {
            lines = null;
            if (!File.Exists(csvPath))
            {
                Debug.LogWarning($"[Localization] CSV not found: {csvPath}");
                return null;
            }
            string csvText = File.ReadAllText(csvPath, Encoding.UTF8);
            if (csvText.StartsWith("﻿"))
                csvText = csvText.Substring(1);
            lines = csvText.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
            if (lines.Length < 2) return null;
            return CmsScriptableObjectImporter.ParseCsvLine(lines[0]);
        }

        private static int FindColumn(string[] headers, string name) =>
            Array.FindIndex(headers, h => string.Equals(h, name, StringComparison.OrdinalIgnoreCase));

        private static void ExportCsv(List<(string key, string ko, string en)> entries, string path)
        {
            var exportDir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(exportDir) && !Directory.Exists(exportDir))
                Directory.CreateDirectory(exportDir);

            var sb = new StringBuilder("key,ko_text,en_text\n");
            foreach (var (key, ko, en) in entries)
                sb.AppendLine($"{EscapeCsv(key)},{EscapeCsv(ko)},{EscapeCsv(en)}");
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        }

        private static string EscapeCsv(string s) =>
            s.Contains(',') || s.Contains('"') || s.Contains('\n')
                ? $"\"{s.Replace("\"", "\"\"")}\"" : s;

        private static void ReportError(bool showDialog, string msg)
        {
            if (showDialog)
                EditorUtility.DisplayDialog("Localization Gather Error", msg, "OK");
            else
                Debug.LogError("[Localization] " + msg);
        }
    }
}
