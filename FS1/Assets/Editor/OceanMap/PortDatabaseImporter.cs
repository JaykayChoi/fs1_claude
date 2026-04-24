using System;
using System.IO;
using System.Text.RegularExpressions;
using FS1.Game.Ocean.Data;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.OceanMap
{
    public static class PortDatabaseImporter
    {
        private const string SourcePath =
            "reference/github_uncharted-waters-2/src/data/portData.ts";

        private const string OutputPath =
            "Assets/Resources/OceanMap/PortDatabase.asset";

        [MenuItem("FS1/Ocean/Import Port Data from portData.ts")]
        public static void Import()
        {
            string fullSource = Path.Combine(Application.dataPath, "../..", SourcePath);

            if (!File.Exists(fullSource))
            {
                Debug.LogError($"[PortDatabaseImporter] Source not found: {fullSource}");
                return;
            }

            string text = File.ReadAllText(fullSource);

            // Match port entry blocks: { name: '...', position: { x: N, y: N }, ... }
            var portPattern = new Regex(
                @"name:\s*'([^']+)'[^}]*?position:\s*\{\s*x:\s*(\d+),\s*y:\s*(\d+)",
                RegexOptions.Singleline);

            var db = ScriptableObject.CreateInstance<PortDatabase>();

            foreach (Match m in portPattern.Matches(text))
            {
                db.ports.Add(new PortEntry
                {
                    name = m.Groups[1].Value,
                    worldX = int.Parse(m.Groups[2].Value),
                    worldY = int.Parse(m.Groups[3].Value),
                });
            }

            if (db.ports.Count == 0)
            {
                Debug.LogWarning("[PortDatabaseImporter] No ports matched. Check regex against portData.ts format.");
                return;
            }

            string fullOutput = Path.Combine(Application.dataPath, "..", OutputPath);
            string dir = Path.GetDirectoryName(fullOutput);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            AssetDatabase.CreateAsset(db, OutputPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log($"[PortDatabaseImporter] Imported {db.ports.Count} ports → {OutputPath}");
        }
    }
}
