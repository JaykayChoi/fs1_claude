using System.Collections.Generic;

namespace FS1.Cms
{
    public static class CmsEx
    {
        private static Dictionary<string, CmsEnumTextRow> enumTextRowByEnum;
        private static Dictionary<EConstructCategory, List<CmsFacilityRow>> facilitiesByCategory;
        private static Dictionary<int, CmsFacilityRow> facilityByNo;

        /// <summary>
        /// Maps enum string name (e.g. "EConstructCategory") to its CmsEnumTextRow.
        /// Use row.GetLocalizedTexts(index) to access locale-aware display strings.
        /// Cached on first access. CmsManager.Initialize() must be called before use.
        /// </summary>
        public static Dictionary<string, CmsEnumTextRow> EnumTextRowByEnum
        {
            get
            {
                if (enumTextRowByEnum == null)
                {
                    LoadEnumTextRow();
                }
                return enumTextRowByEnum;
            }
        }

        /// <summary>
        /// Returns localized display string for a given enum value index, or empty string if not found.
        /// </summary>
        public static string GetLocalizedEnumText(string enumName, int index)
        {
            return EnumTextRowByEnum.TryGetValue(enumName, out CmsEnumTextRow row)
                ? row.GetLocalizedTexts(index)
                : string.Empty;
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

        /// <summary>
        /// Maps CmsFacilityNo (int) to CmsFacilityRow for O(1) lookup.
        /// Cached on first access. CmsManager.Initialize() must be called before use.
        /// </summary>
        public static Dictionary<int, CmsFacilityRow> FacilityByNo
        {
            get
            {
                if (facilityByNo == null)
                {
                    LoadFacilityByNo();
                }
                return facilityByNo;
            }
        }

        public static void Clear()
        {
            enumTextRowByEnum = null;
            facilitiesByCategory = null;
            facilityByNo = null;
        }

        private static void LoadEnumTextRow()
        {
            enumTextRowByEnum = new Dictionary<string, CmsEnumTextRow>();
            foreach (CmsEnumTextRow row in CmsManager.GetAllEnumTextRows())
            {
                enumTextRowByEnum[row.Enum] = row;
            }
        }

        private static void LoadFacilityByNo()
        {
            facilityByNo = new Dictionary<int, CmsFacilityRow>();
            foreach (CmsFacilityRow row in CmsManager.GetAllFacilityRows())
            {
                facilityByNo[row.No] = row;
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
