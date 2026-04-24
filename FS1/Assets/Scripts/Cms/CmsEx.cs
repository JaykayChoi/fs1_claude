using System.Collections.Generic;

namespace FS1.Cms
{
    public static class CmsEx
    {
        private static Dictionary<string, List<string>> enumTextByEnum;
        private static Dictionary<EConstructCategory, List<CmsFacilityRow>> facilitiesByCategory;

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

        /// <summary>
        /// Maps EConstructCategory to the list of facilities in that category.
        /// Cached on first access. CmsManager.Initialize() must be called before use.
        /// </summary>
        public static Dictionary<EConstructCategory, List<CmsFacilityRow>> FacilitiesByCategory
        {
            get
            {
                if (facilitiesByCategory == null)
                {
                    LoadFacilitiesByCategory();
                }
                return facilitiesByCategory;
            }
        }

        public static void Clear()
        {
            enumTextByEnum = null;
            facilitiesByCategory = null;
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

        private static void LoadFacilitiesByCategory()
        {
            facilitiesByCategory = new Dictionary<EConstructCategory, List<CmsFacilityRow>>();
            foreach (CmsFacilityRow row in CmsManager.GetAllFacilityRows())
            {
                EConstructCategory cat = row.ConstructCategory;
                if (!facilitiesByCategory.TryGetValue(cat, out List<CmsFacilityRow> list))
                {
                    list = new List<CmsFacilityRow>();
                    facilitiesByCategory[cat] = list;
                }
                list.Add(row);
            }
        }
    }
}
