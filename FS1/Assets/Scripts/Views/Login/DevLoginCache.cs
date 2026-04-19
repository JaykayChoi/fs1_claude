#if UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;

namespace FS1.Views.Login
{
    internal static class DevLoginCache
    {
        private static readonly string FilePath =
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", "LocalData", "dev_login.json"));

        internal static (string account, string password) Load()
        {
            try
            {
                if (!File.Exists(FilePath))
                {
                    return (string.Empty, string.Empty);
                }

                string json = File.ReadAllText(FilePath);
                var data = JsonUtility.FromJson<CacheData>(json);
                return (data.account ?? string.Empty, data.password ?? string.Empty);
            }
            catch (Exception)
            {
                return (string.Empty, string.Empty);
            }
        }

        internal static void Save(string account, string password)
        {
            try
            {
                string dir = Path.GetDirectoryName(FilePath);
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var data = new CacheData { account = account, password = password };
                File.WriteAllText(FilePath, JsonUtility.ToJson(data));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[DevLoginCache] Save failed: {e.Message}");
            }
        }

        [Serializable]
        private class CacheData
        {
            public string account;
            public string password;
        }
    }
}
#endif
