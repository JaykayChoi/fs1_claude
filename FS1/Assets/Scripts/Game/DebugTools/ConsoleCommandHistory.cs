using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools
{
    internal static class ConsoleCommandHistory
    {
        private const int MaxEntries = 50;

        private static readonly string FilePath =
            Path.GetFullPath(
                Path.Combine(Application.dataPath, "..", "LocalData", "console_history.json"));

        internal static List<string> Load()
        {
            try
            {
                if (!File.Exists(FilePath))
                {
                    return new List<string>();
                }

                string json = File.ReadAllText(FilePath);
                var data = JsonUtility.FromJson<HistoryData>(json);
                return data.entries ?? new List<string>();
            }
            catch (Exception)
            {
                return new List<string>();
            }
        }

        internal static void Save(List<string> entries)
        {
            try
            {
                string dir = Path.GetDirectoryName(FilePath);
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var data = new HistoryData { entries = entries };
                File.WriteAllText(FilePath, JsonUtility.ToJson(data));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[ConsoleCommandHistory] Save failed: {e.Message}");
            }
        }

        internal static void Add(List<string> entries, string command)
        {
            entries.Remove(command);
            entries.Add(command);
            while (entries.Count > MaxEntries)
            {
                entries.RemoveAt(0);
            }
        }

        [Serializable]
        private class HistoryData
        {
            public List<string> entries;
        }
    }
}
#endif
