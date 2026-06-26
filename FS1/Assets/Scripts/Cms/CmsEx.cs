using System.Collections.Generic;

namespace FS1.Cms
{
    public static class CmsEx
    {
        // Pairs one UserLevel row's cumulative-Exp requirement with its level number, the
        // client mirror of go/cms/ex.go's fUserLevelThreshold. RequiredTotalExp is widened to
        // long here so a high-level account's total Exp (which can exceed int range) never
        // truncates in the comparison.
        private readonly struct UserLevelThreshold
        {
            public readonly long RequiredTotalExp;
            public readonly int Level;

            public UserLevelThreshold(long requiredTotalExp, int level)
            {
                RequiredTotalExp = requiredTotalExp;
                Level = level;
            }
        }

        private static Dictionary<string, CmsEnumTextRow> enumTextRowByEnum;
        private static Dictionary<EConstructCategory, List<CmsFacilityRow>> facilitiesByCategory;
        private static Dictionary<int, CmsFacilityRow> facilityByNo;

        // (port_no -> (item_no -> CmsMarketRow)) — the client mirror of go cms.MarketByPortItem
        // (cms/ex.go). The single source of trade-market membership + BuyPricePercent: an item is
        // sold at a port iff its item_no is in that port's inner map (buy membership gate), and the
        // row carries the per-ITEM BuyPricePercent (shared by all of that item's goods, since
        // item->goods is 1:N). Also drives the sell-side home-port buyback test (the docked port is
        // a home/buying port for a goods iff its item_no is in the port's map). Built once.
        private static Dictionary<int, Dictionary<int, CmsMarketRow>> marketByPortItem;

        // goods_no -> its POSITIONAL index in the goods table — the client mirror of go
        // cms.GoodsIndexByNo (cms/ex.go). Phase-1 sell pricing reads
        // Port.SellPricePercents[GoodsIndexByNo[goodsNo]]: that slice is a per-(port,goods) matrix
        // row whose slot i maps to the goods at array position i (validated dense == goods count or
        // empty by the go testTradeCms). Records the ACTUAL array position (NOT No-1) so a sparse or
        // reordered goods table still maps correctly. Built once.
        private static Dictionary<int, int> goodsIndexByNo;

        // (port_no -> item_nos in Market.No ascending order) — the CMS-defined display order for
        // the market buy list. Each item_no appears exactly once per port (one Market row per port×item
        // pair). BuildRows() iterates this list so items always appear in the designer-assigned CMS
        // order rather than the server's 시세 arrival order. Built once.
        private static Dictionary<int, List<int>> portMarketGoods;

        // Every UserLevel row's (RequiredTotalExp, level) pair, sorted ascending by
        // RequiredTotalExp — the client mirror of go's gUserLevelThresholds. Built once on
        // first access so UserLevelFromExp binary-searches instead of scanning every call (the
        // CmsEx no-raw-iteration rule). null until LoadUserLevelThresholds runs.
        private static List<UserLevelThreshold> userLevelThresholds;

        // The ItemNo of the single Exp (experience) item — the item whose total amount equals
        // the user's cumulative Exp. Resolved once by scanning items for ItemType == Exp (the
        // client mirror of go's loadExpItemNo / ExpItemNo). 0 (ItemNoInvalid) when no Exp item
        // is defined — callers treat that as "no Exp gating". Lazily resolved alongside the
        // thresholds.
        private static int expItemNo;
        private static bool expItemNoResolved;

        // The number of DISTINCT crew_nos a fresh account is seeded with (crew_nos across all
        // crew-type default items) — the client mirror of go cms.DefaultCrewNos length. Resolved
        // once; 0 only when no crew-type default item exists.
        private static int defaultCrewCount;
        private static bool defaultCrewCountResolved;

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

        // The ItemNo of the Exp item (ItemType == Exp), or 0 when none is defined — the client
        // mirror of go cms.ExpItemNo. Resolved once and cached. Used by UserLevelFromExp callers
        // to find the total-Exp amount in the inventory; in the localbackend the storage level-up gate reads
        // it from the in-memory item model.
        public static int ExpItemNo
        {
            get
            {
                if (!expItemNoResolved)
                {
                    LoadExpItemNo();
                }
                return expItemNo;
            }
        }

        // Resolves a user's level from their cumulative total Exp — the client mirror of go
        // cms.UserLevelFromExp. Returns the level of the highest UserLevel row whose
        // RequiredTotalExp does not exceed totalExp: below the first threshold clamps to the
        // first (lowest) level, beyond the top threshold clamps to the max (last) level, and 0
        // only when no UserLevel rows exist. O(log n) binary search over the sorted thresholds.
        public static int UserLevelFromExp(long totalExp)
        {
            if (userLevelThresholds == null)
            {
                LoadUserLevelThresholds();
            }
            if (userLevelThresholds.Count == 0)
            {
                return 0;
            }

            // Find the first threshold strictly greater than totalExp; the level just before it
            // is the user's level. If even the first threshold is greater, clamp to the lowest
            // level (idx 0). Mirrors go's sort.Search + idx==0 clamp.
            int lo = 0;
            int hi = userLevelThresholds.Count;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (userLevelThresholds[mid].RequiredTotalExp > totalExp)
                {
                    hi = mid;
                }
                else
                {
                    lo = mid + 1;
                }
            }
            if (lo == 0)
            {
                return userLevelThresholds[0].Level;
            }
            return userLevelThresholds[lo - 1].Level;
        }

        // The starting owned-crew count of a fresh account (distinct default crew_nos) — the inn
        // TUTORIAL gate (owned crew count == this). Client mirror of go cms.DefaultCrewNos length.
        // Cached on first access. CmsManager.Initialize() must be called before use.
        public static int DefaultCrewCount
        {
            get
            {
                if (!defaultCrewCountResolved)
                {
                    LoadDefaultCrewCount();
                }
                return defaultCrewCount;
            }
        }

        /// <summary>
        /// (port_no -> (item_no -> CmsMarketRow)) — trade-market membership + per-item
        /// BuyPricePercent. Client mirror of go cms.MarketByPortItem. Cached on first access.
        /// CmsManager.Initialize() must be called before use.
        /// </summary>
        public static Dictionary<int, Dictionary<int, CmsMarketRow>> MarketByPortItem
        {
            get
            {
                if (marketByPortItem == null)
                {
                    LoadTradeEx();
                }
                return marketByPortItem;
            }
        }

        /// <summary>
        /// goods_no -> its positional index in the goods table (the SellPricePercents matrix
        /// column index). Client mirror of go cms.GoodsIndexByNo. Cached on first access.
        /// CmsManager.Initialize() must be called before use.
        /// </summary>
        public static Dictionary<int, int> GoodsIndexByNo
        {
            get
            {
                if (goodsIndexByNo == null)
                {
                    LoadTradeEx();
                }
                return goodsIndexByNo;
            }
        }

        // (port_no -> item_nos in Market.No ascending order). The MarketPopupViewModel's
        // BuildRows() iterates this to present buy items in the CMS-defined order.
        // Cached on first access. CmsManager.Initialize() must be called before use.
        public static Dictionary<int, List<int>> PortMarketGoods
        {
            get
            {
                if (portMarketGoods == null)
                {
                    LoadPortMarketGoods();
                }
                return portMarketGoods;
            }
        }

        public static void Clear()
        {
            enumTextRowByEnum = null;
            facilitiesByCategory = null;
            facilityByNo = null;
            userLevelThresholds = null;
            expItemNo = 0;
            expItemNoResolved = false;
            defaultCrewCount = 0;
            defaultCrewCountResolved = false;
            marketByPortItem = null;
            goodsIndexByNo = null;
            portMarketGoods = null;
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

        // Builds the ascending-by-RequiredTotalExp threshold list once (the go
        // loadUserLevelThresholds mirror). The sanctioned one-time loadXxx() scan over the CMS
        // rows (only per-call scans are forbidden by the CmsEx rule).
        private static void LoadUserLevelThresholds()
        {
            userLevelThresholds = new List<UserLevelThreshold>();
            foreach (CmsUserLevelRow row in CmsManager.GetAllUserLevelRows())
            {
                userLevelThresholds.Add(new UserLevelThreshold(row.RequiredTotalExp, row.No));
            }
            userLevelThresholds.Sort((a, b) => a.RequiredTotalExp.CompareTo(b.RequiredTotalExp));
        }

        // Resolves ExpItemNo once by scanning items for ItemType == Exp (the go loadExpItemNo
        // mirror). The Exp item is expected to be unique; this picks the first one found and
        // leaves expItemNo at 0 when none exists (callers treat 0 as "no Exp gating"). The
        // sanctioned one-time loadXxx() scan.
        private static void LoadExpItemNo()
        {
            expItemNo = 0;
            foreach (CmsItemRow row in CmsManager.GetAllItemRows())
            {
                if (row.ItemType == EItemType.Exp)
                {
                    expItemNo = row.No;
                    break;
                }
            }
            expItemNoResolved = true;
        }

        // Builds the trade-pricing ex-maps (MarketByPortItem + GoodsIndexByNo) once — the client
        // mirror of go cms/ex.go's loadTradeEx. The sanctioned one-time loadXxx() scan over the CMS
        // rows (only per-call scans are forbidden by the CmsEx rule). Both maps are built together
        // so a single first-access pays the cost once.
        private static void LoadTradeEx()
        {
            marketByPortItem = new Dictionary<int, Dictionary<int, CmsMarketRow>>();
            foreach (CmsMarketRow row in CmsManager.GetAllMarketRows())
            {
                if (row == null)
                {
                    continue;
                }
                if (!marketByPortItem.TryGetValue(row.PortNo, out Dictionary<int, CmsMarketRow> byItem))
                {
                    byItem = new Dictionary<int, CmsMarketRow>();
                    marketByPortItem[row.PortNo] = byItem;
                }
                byItem[row.ItemNo] = row;
            }

            // Positional index: goods array position i <-> slot i in Port.SellPricePercents. Record
            // the actual position (NOT No-1) so a sparse/reordered goods table still maps correctly
            // (go cms/ex.go does the same).
            goodsIndexByNo = new Dictionary<int, int>();
            int idx = 0;
            foreach (CmsGoodsRow row in CmsManager.GetAllGoodsRows())
            {
                if (row == null)
                {
                    idx++;
                    continue;
                }
                goodsIndexByNo[row.No] = idx;
                idx++;
            }
        }

        // Collects all Market rows, sorts by No ascending, and builds the per-port ordered
        // item list. Sorting first ensures that within each port the items appear in the
        // Market-row insertion order the designer assigned, regardless of Dictionary iteration
        // order from GetAllMarketRows(). One item_no per Market row (each port×item pair is
        // one row), so no duplicates within a port. The sanctioned one-time loadXxx() scan.
        private static void LoadPortMarketGoods()
        {
            portMarketGoods = new Dictionary<int, List<int>>();
            var sorted = new List<CmsMarketRow>();
            foreach (CmsMarketRow row in CmsManager.GetAllMarketRows())
            {
                if (row != null)
                {
                    sorted.Add(row);
                }
            }
            sorted.Sort((a, b) => a.No.CompareTo(b.No));
            foreach (CmsMarketRow row in sorted)
            {
                if (!portMarketGoods.TryGetValue(row.PortNo, out List<int> list))
                {
                    list = new List<int>();
                    portMarketGoods[row.PortNo] = list;
                }
                list.Add(row.ItemNo);
            }
        }

        // Counts the DISTINCT crew_nos across all crew-type default items — the giveDefaults
        // routing (a crew-type default item seeds a crews row) mirror, and the go
        // loadDefaultCrewNos mirror. The sanctioned one-time loadXxx() scan.
        private static void LoadDefaultCrewCount()
        {
            var seen = new HashSet<int>();
            foreach (CmsDefaultItemRow row in CmsManager.GetAllDefaultItemRows())
            {
                CmsItemRow item = row.ItemNoRow;
                if (item == null || !ItemTypeEx.IsCrewType(item.ItemType))
                {
                    continue;
                }
                foreach (CmsCrewRow crew in item.CrewNoRows)
                {
                    if (crew != null)
                    {
                        seen.Add(crew.No);
                    }
                }
            }
            defaultCrewCount = seen.Count;
            defaultCrewCountResolved = true;
        }
    }
}
