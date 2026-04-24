using System.Collections.Generic;

namespace FS1.Cms
{
    public static class CmsEx
    {
        private static Dictionary<string, List<string>> enumTextByEnum;

        /// <summary>
        /// Maps enum string name to display texts (e.g. "EConstructCategory" → ["None", "기초 자원", ...]).
        /// Cached on first access. CmsManager.Initialize() must be called before use.
        /// </summary>
        public static Dictionary<string, List<string>> EnumTextByEnum
        {
            get
            {
                if (enumTextByEnum == null)
                {
                    LoadEnumText();
                }
                return enumTextByEnum;
            }
        }

        public static void Clear()
        {
            enumTextByEnum = null;
        }

        private static void LoadEnumText()
        {
            var rows = CmsManager.GetAllEnumTextRows();
            enumTextByEnum = new Dictionary<string, List<string>>();
            foreach (CmsEnumTextRow row in rows)
            {
                enumTextByEnum[row.Enum] = row.Texts;
            }
        }
    }
}
