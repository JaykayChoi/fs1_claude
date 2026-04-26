using System;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace FS1.Cms
{
    public static class CmsLocalization
    {
        public static event Action LocaleChanged;

        // SubsystemRegistration: runs before scene load → subscribes before BootstrapController.Start()
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Init()
        {
            LocalizationSettings.SelectedLocaleChanged += _ => LocaleChanged?.Invoke();
        }

        public static string Get(string table, string key, string fallback)
        {
            if (!LocalizationSettings.HasSettings || LocalizationSettings.StringDatabase == null)
                return fallback;

            try
            {
                var stringTable = LocalizationSettings.StringDatabase.GetTable(table);
                if (stringTable == null) return fallback;

                var entry = stringTable.GetEntry(key);
                if (entry == null) return fallback;

                var result = entry.GetLocalizedString();
                return string.IsNullOrEmpty(result) ? fallback : result;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[CmsLocalization] Failed to get '{table}/{key}': {e.Message}");
                return fallback;
            }
        }
    }
}
