using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Models;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.ViewModels.Shipyard
{
    /// <summary>
    /// Read-only presentation model for the 조선소(Shipyard) build popup. Drives a ship catalog
    /// (all <see cref="ICmsProvider.GetAllShipRows"/>), a per-ship detail pane, and the shipyard
    /// build state machine (idle / building / done) over <see cref="IFleetStore.Shipyard"/>.
    ///
    /// Real data: ship names / required shipyard level / build time / material costs (CMS), the
    /// shipyard level + exp (fleet store), and material affordability judged against the SAME
    /// combined pool the go server / LocalShipyardBackend actually consumes buildShip from:
    /// warehouse stock PLUS, when the FirstFleet is docked at the homestead port, that fleet's
    /// 선창 cargo (via <see cref="HomesteadCargoAvailability.CombinedOwned"/>). FAKE placeholders
    /// (clearly marked, pending future CMS columns): the 4 detail stats (속도/선창/내구/화포), the
    /// flavor paragraph, and the art slot.
    ///
    /// Display-only: it never mutates a store. The two mutations go through the InputBlocking-
    /// decorated <see cref="IShipyardBackend"/> port; their responses refresh
    /// <see cref="IFleetStore.Shipyard"/> (already ingested by FleetStore), which raises
    /// <see cref="IFleetStore.ShipyardChanged"/> → <see cref="ShipyardChanged"/> so the popup
    /// re-renders. Registered as a DI singleton; the View re-reads live state on every open.
    /// </summary>
    public sealed class ShipyardPopupViewModel
    {
        private readonly IFleetStore fleetStore;
        private readonly IShipyardBackend shipyardBackend;
        private readonly ICmsProvider cms;
        private readonly IItemStore itemStore;

        // The currently-selected ship in the catalog (0 = none). The View selects the first ship
        // on open when this is invalid.
        private ShipNo selected = ShipNo.Invalid;

        public ShipyardPopupViewModel(
            IFleetStore fleetStore, IShipyardBackend shipyardBackend, ICmsProvider cms,
            IItemStore itemStore)
        {
            this.fleetStore = fleetStore;
            this.shipyardBackend = shipyardBackend;
            this.cms = cms;
            this.itemStore = itemStore;
        }

        // ── Store observation (drives the popup's live refresh) ──────────────────────────
        //
        // The View subscribes to ShipyardChanged instead of reaching into the stores directly
        // (CLIENT_RULE §10.2). BeginObserving / StopObserving wire this VM to the underlying store
        // events and are driven by the View's popup open / close, so nothing is subscribed while
        // the cached popup is hidden. Subscription lives in a method, never the ctor (DI_GUIDE
        // Rule 3: no side effects in a DI-resolved constructor).

        /// <summary>
        /// Raised when the shipyard snapshot, the item inventory, OR the docked 선창 cargo changed —
        /// the popup rebuilds its header, catalog badges/locks, materials affordability, and footer
        /// state. Folds the fleet store's ShipyardChanged (build slot / exp / level), the item store's
        /// ItemsChanged (a build's warehouse deduction, or any spend/gain that flips affordability),
        /// and the fleet store's FleetCargoChanged (a docked 선창 load/unload/build that changes the
        /// cargo half of the combined affordability pool).
        /// </summary>
        public event Action ShipyardChanged;

        /// <summary>Raised when the selected ship changed (the View rebuilds the detail pane).</summary>
        public event Action SelectionChanged;

        private bool observing;

        /// <summary>
        /// Start mirroring the shipyard + item store events onto <see cref="ShipyardChanged"/>.
        /// Idempotent. Called by the View on popup open; paired with <see cref="StopObserving"/>.
        /// </summary>
        public void BeginObserving()
        {
            if (observing)
            {
                return;
            }
            fleetStore.ShipyardChanged += OnStoreShipyardChanged;
            fleetStore.FleetCargoChanged += OnFleetCargoChanged;
            itemStore.ItemsChanged += OnStoreItemsChanged;
            observing = true;
        }

        /// <summary>Stop mirroring the store events (see <see cref="BeginObserving"/>). Idempotent.</summary>
        public void StopObserving()
        {
            if (!observing)
            {
                return;
            }
            fleetStore.ShipyardChanged -= OnStoreShipyardChanged;
            fleetStore.FleetCargoChanged -= OnFleetCargoChanged;
            itemStore.ItemsChanged -= OnStoreItemsChanged;
            observing = false;
        }

        private void OnStoreShipyardChanged()
        {
            ShipyardChanged?.Invoke();
        }

        private void OnStoreItemsChanged()
        {
            ShipyardChanged?.Invoke();
        }

        // A docked 선창 load/unload/build changed the cargo half of the combined affordability pool
        // (HomesteadCargoAvailability.CombinedOwned) with no shipyard or warehouse signal, so
        // re-render materials affordability. Mirrors the ItemsChanged wiring above.
        private void OnFleetCargoChanged()
        {
            ShipyardChanged?.Invoke();
        }

        // ── Selection ──────────────────────────────────────────────────────────────────

        /// <summary>The selected ship (0 = none).</summary>
        public ShipNo Selected => selected;

        /// <summary>True when a valid ship is selected (its CMS row exists).</summary>
        public bool HasSelection => selected.IsValid && cms.GetShip(selected) != null;

        /// <summary>
        /// Select a ship by its CMS No. A no-op (no event) when it is already selected, so a
        /// re-click of the same row does not thrash the detail rebuild.
        /// </summary>
        public void Select(ShipNo shipNo)
        {
            if (selected.Value == shipNo.Value)
            {
                return;
            }
            selected = shipNo;
            SelectionChanged?.Invoke();
        }

        // ── Header (shipyard level + exp) ────────────────────────────────────────────────

        // The shipyard snapshot; null until the first FleetStatus arrives. A null snapshot reads as
        // the schema default {level 1, exp 0, idle} so the header renders sensibly before load.
        // Fully qualified: this namespace (FS1.ViewModels.Shipyard) would otherwise shadow the
        // FS1.Network.Shipyard type name.
        private FS1.Network.Shipyard Yard => fleetStore.Shipyard;

        /// <summary>The shipyard facility level (schema default 1 before the first status).</summary>
        public int ShipyardLevel => Yard?.Level ?? 1;

        /// <summary>The next shipyard level's CMS row, or null at max level (no next row).</summary>
        private CmsShipyardLevelRow NextLevelRow => cms.GetShipyardLevel(ShipyardLevel + 1);

        /// <summary>True when there is no next shipyard level (the bar reads full).</summary>
        private bool IsMaxShipyardLevel => NextLevelRow == null || NextLevelRow.RequiredTotalExp <= 0;

        /// <summary>
        /// Exp filled INTO the current shipyard level = total shipyard Exp minus this level's
        /// cumulative <c>RequiredTotalExp</c> threshold. The bar reads <see cref="ExpCur"/> /
        /// <see cref="ExpMax"/>, so it fills 0→100% within the level band and RESETS to 0 right after
        /// a level-up (level-band fill, not cumulative). At max level it reports a full 1/1. Clamped
        /// to >= 0.
        /// </summary>
        public long ExpCur =>
            IsMaxShipyardLevel ? 1 : System.Math.Max(0, (Yard?.Exp ?? 0) - CurrentLevelThreshold());

        /// <summary>
        /// Size of the current level's Exp band = next level's <c>RequiredTotalExp</c> minus this
        /// level's. With <see cref="ExpCur"/>/<see cref="ExpMax"/> band-relative the bar empties on
        /// each level-up. At max level (no next row) returns 1 (paired with a full <see cref="ExpCur"/>)
        /// so the bar reads 100% without dividing by zero.
        /// </summary>
        public long ExpMax
        {
            get
            {
                if (IsMaxShipyardLevel)
                {
                    return 1;
                }
                long band = NextLevelRow.RequiredTotalExp - CurrentLevelThreshold();
                return band > 0 ? band : 1;
            }
        }

        // This level's cumulative Exp threshold (the current shipyard level row's RequiredTotalExp) —
        // the subtraction base that makes ExpCur level-band-relative. 0 when the level row is missing.
        private long CurrentLevelThreshold()
        {
            CmsShipyardLevelRow cur = cms.GetShipyardLevel(ShipyardLevel);
            return cur != null ? cur.RequiredTotalExp : 0;
        }

        // ── Ship catalog ─────────────────────────────────────────────────────────────────

        /// <summary>
        /// Build the full ship catalog from CMS, in row order. Each entry carries the real name,
        /// required shipyard level (<c>ShipyardLevelLimit</c>), the locked flag (req level exceeds
        /// the shipyard level), and the building flag (this ship occupies the build slot). Invalid
        /// (No == 0) rows are skipped.
        /// </summary>
        public List<ShipListEntryVm> BuildShipList()
        {
            var list = new List<ShipListEntryVm>();
            int yardLevel = ShipyardLevel;
            ShipNo building = BuildingShipNo;
            foreach (CmsShipRow row in cms.GetAllShipRows())
            {
                if (row == null || row.IsInvalid())
                {
                    continue;
                }
                list.Add(new ShipListEntryVm(
                    shipNo: row.GetCmsType(),
                    name: row.Name,
                    reqLevel: row.ShipyardLevelLimit,
                    locked: row.ShipyardLevelLimit > yardLevel,
                    building: building.IsValid && building.Value == row.No));
            }
            return list;
        }

        // ── Selected ship detail ─────────────────────────────────────────────────────────

        private CmsShipRow SelectedRow => cms.GetShip(selected);

        /// <summary>Selected ship's localized name (empty when nothing valid is selected).</summary>
        public string SelectedName => SelectedRow?.Name ?? string.Empty;

        /// <summary>
        /// FAKE placeholder stats (속도/선창/내구/화포) for the selected ship — deterministic per
        /// ship No, clearly marked pending future CMS stat columns (CmsShipRow carries no stats).
        /// Each stat's percent is value/max so the mini-bars render plausibly.
        /// </summary>
        public List<StatVm> SelectedStats
        {
            get
            {
                var list = new List<StatVm>(4);
                CmsShipRow row = SelectedRow;
                if (row == null)
                {
                    return list;
                }
                // FAKE deterministic ranges — a stable hash per (No, salt) mapped into plausible
                // gameplay ranges. NOT real balance data.
                int speed = 8 + StableHash(row.No, 11) % 13;     // 8..20 kn
                int hold = 4 + StableHash(row.No, 23) % 67;      // 4..70 칸
                int dur = 40 + StableHash(row.No, 37) % 611;     // 40..650
                int cannon = StableHash(row.No, 53) % 37;        // 0..36 문
                list.Add(new StatVm("속도", $"{speed} kn", Percent(speed, 20)));
                list.Add(new StatVm("선창", $"{hold} 칸", Percent(hold, 70)));
                list.Add(new StatVm("내구", dur.ToString(), Percent(dur, 650)));
                list.Add(new StatVm("화포", $"{cannon} 문", Percent(cannon, 36)));
                return list;
            }
        }

        /// <summary>Selected ship's required shipyard level (<c>ShipyardLevelLimit</c>).</summary>
        public int SelectedReqLevel => SelectedRow?.ShipyardLevelLimit ?? 0;

        /// <summary>True when the selected ship's required shipyard level exceeds the current level.</summary>
        public bool SelectedLocked => SelectedRow != null && SelectedReqLevel > ShipyardLevel;

        /// <summary>
        /// Fold the selected ship's material requirement into distinct (itemNo, amount) needs and
        /// build the display list (icon address + name + grade + short flag). The fold mirrors the
        /// authority (LocalShipyardBackend / go witem.ValidateOptionalDiff): iterate min(Nos,Amounts),
        /// drop amount &lt;= 0, and SUM duplicate item_nos — so affordability is judged against the
        /// same summed requirement the backend actually consumes. Empty when no ship is selected.
        /// </summary>
        public List<ShipMaterialVm> BuildSelectedMaterials()
        {
            var list = new List<ShipMaterialVm>();
            foreach ((int itemNo, long amount) in FoldSelectedNeeds())
            {
                CmsItemRow itemRow = cms.GetItem(new ItemNo(itemNo));
                bool isShort =
                    HomesteadCargoAvailability.CombinedOwned(
                        itemStore, fleetStore, cms, new ItemNo(itemNo)) < amount;
                list.Add(new ShipMaterialVm(
                    itemNo: itemNo,
                    amount: amount,
                    iconAddress: itemRow?.Image,
                    name: itemRow?.Name ?? string.Empty,
                    grade: itemRow?.ItemGrade ?? EItemGrade.Common,
                    isShort: isShort));
            }
            return list;
        }

        /// <summary>
        /// Build the selected ship's 획득(acquire) reward cells, in display order: [경험치, 선박].
        /// Empty when no ship is selected. Both are real data (no FAKE stats involved):
        ///   1. 경험치 — the user Exp granted on collect (<c>ShipyardExp</c> is folded into the Exp
        ///      vault item by the getShip authority). Icon = the CMS Exp item's icon
        ///      (<see cref="CmsEx.ExpItemNo"/> → <see cref="ICmsProvider.GetItem(ItemNo)"/>.Image);
        ///      when no Exp item is defined (ExpItemNo == 0) the address is null → the View renders a
        ///      placeholder box but still shows the amount. Count = ShipyardExp, shown.
        ///   2. 선박 — the built ship itself. There is NO CMS ship art/icon, so the address is always
        ///      null → the View renders a placeholder box; name = the ship's name; no count.
        /// </summary>
        public List<ShipRewardVm> BuildSelectedRewards()
        {
            var list = new List<ShipRewardVm>(2);
            CmsShipRow row = SelectedRow;
            if (row == null)
            {
                return list;
            }

            // Exp reward. Resolve the Exp item's icon + grade from CMS (mirrors go cms.ExpItemNo);
            // a null address (no Exp item) drives the View's placeholder path.
            string expIcon = null;
            EItemGrade expGrade = EItemGrade.Common;
            int expItemNo = CmsEx.ExpItemNo;
            if (expItemNo != 0)
            {
                CmsItemRow expRow = cms.GetItem(new ItemNo(expItemNo));
                expIcon = expRow?.Image;
                expGrade = expRow?.ItemGrade ?? EItemGrade.Common;
            }
            list.Add(new ShipRewardVm(
                label: "경험치",
                iconAddress: expIcon,
                grade: expGrade,
                amount: row.ShipyardExp,
                showCount: true));

            // Ship reward — always a placeholder (no CMS ship art/icon exists), no count.
            list.Add(new ShipRewardVm(
                label: row.Name,
                iconAddress: null,
                grade: EItemGrade.Common,
                amount: 0,
                showCount: false));

            return list;
        }

        /// <summary>
        /// True when EVERY folded material need of the selected ship is affordable from the combined
        /// pool the buildShip authority actually consumes: warehouse stock plus, when the FirstFleet
        /// is docked at the homestead port, that fleet's 선창 cargo
        /// (<see cref="HomesteadCargoAvailability.CombinedOwned"/>). An empty requirement is trivially
        /// affordable.
        /// </summary>
        public bool SelectedAffordable
        {
            get
            {
                foreach ((int itemNo, long amount) in FoldSelectedNeeds())
                {
                    if (HomesteadCargoAvailability.CombinedOwned(
                            itemStore, fleetStore, cms, new ItemNo(itemNo)) < amount)
                    {
                        return false;
                    }
                }
                return true;
            }
        }

        // Fold the selected ship's material lists into distinct summed needs — the client mirror of
        // the authority's spend fold (go witem.FoldMaterialNeeds / LocalShipyardBackend): iterate the
        // material Nos, skip amount <= 0, sum duplicate item_nos, preserve first-seen order for a
        // stable cost row. The authority defaults a missing amount index to 1; this fold instead
        // iterates min(Nos, Amounts). Both agree because every cms.Ship row is authored with
        // equal-length MaterialItemNos/MaterialItemAmounts (D1 invariant the authority relies on), so
        // no No is ever unmatched — the two folds produce identical needs.
        private List<(int itemNo, long amount)> FoldSelectedNeeds()
        {
            var order = new List<int>();
            var needByNo = new Dictionary<int, long>();
            CmsShipRow row = SelectedRow;
            if (row?.MaterialItemNos == null || row.MaterialItemAmounts == null)
            {
                return new List<(int, long)>();
            }
            int count = Math.Min(row.MaterialItemNos.Count, row.MaterialItemAmounts.Count);
            for (int i = 0; i < count; i++)
            {
                int itemNo = row.MaterialItemNos[i];
                long amount = row.MaterialItemAmounts[i];
                if (amount <= 0)
                {
                    continue;
                }
                if (needByNo.TryGetValue(itemNo, out long prev))
                {
                    needByNo[itemNo] = prev + amount;
                }
                else
                {
                    needByNo[itemNo] = amount;
                    order.Add(itemNo);
                }
            }
            var needs = new List<(int, long)>(order.Count);
            foreach (int itemNo in order)
            {
                needs.Add((itemNo, needByNo[itemNo]));
            }
            return needs;
        }

        // ── Build state machine ──────────────────────────────────────────────────────────

        /// <summary>The ship currently occupying the build slot (0 = shipyard idle).</summary>
        public ShipNo BuildingShipNo => Yard?.BuildingShipNo ?? ShipNo.Invalid;

        /// <summary>True when the shipyard is building some ship (the slot is occupied).</summary>
        public bool IsShipyardBusy => BuildingShipNo.IsValid;

        /// <summary>True when the ship in the build slot IS the selected ship (footer shows progress).</summary>
        public bool IsSelectedBuilding => IsShipyardBusy && BuildingShipNo.Value == selected.Value;

        /// <summary>Localized name of the ship being built (empty when idle).</summary>
        public string BuildingShipName => cms.GetShip(BuildingShipNo)?.Name ?? string.Empty;

        // The building ship's total build time in seconds (0 when idle / row missing).
        private int BuildingShipbuildTimeSec => cms.GetShip(BuildingShipNo)?.ShipbuildingTimeSec ?? 0;

        // The build start stamp (unix seconds; 0 while idle).
        private long BuildingStartUnixSec => Yard?.BuildingStartUnixSec.Value ?? 0;

        /// <summary>
        /// Build progress fraction in [0,1] of the ship in the build slot, from
        /// <c>(now - BuildingStartUnixSec) / ShipbuildingTimeSec</c> clamped. 0 when idle; 1 when the
        /// build time is non-positive (instantly collectable) or elapsed. Wall-clock based (the
        /// stamps are wall-clock unix seconds, localbackend + go server alike).
        /// </summary>
        public float BuildFraction()
        {
            if (!IsShipyardBusy)
            {
                return 0f;
            }
            int total = BuildingShipbuildTimeSec;
            if (total <= 0)
            {
                return 1f;
            }
            long elapsed = NowUnixSec() - BuildingStartUnixSec;
            if (elapsed <= 0)
            {
                return 0f;
            }
            if (elapsed >= total)
            {
                return 1f;
            }
            return (float)elapsed / total;
        }

        /// <summary>Remaining build seconds of the ship in the slot (0 when idle or elapsed).</summary>
        public int BuildRemainingSec()
        {
            if (!IsShipyardBusy)
            {
                return 0;
            }
            long remain = BuildingStartUnixSec + BuildingShipbuildTimeSec - NowUnixSec();
            if (remain < 0)
            {
                return 0;
            }
            return remain > int.MaxValue ? int.MaxValue : (int)remain;
        }

        /// <summary>
        /// True when 건조 시작 is allowed for the selected ship: a valid ship is selected, the shipyard
        /// is idle, the ship is unlocked, and its materials are affordable. The View disables the CTA
        /// and shows <see cref="IdleNote"/> otherwise; the authority re-validates regardless.
        /// </summary>
        public bool CanBuildSelected =>
            HasSelection && !IsShipyardBusy && !SelectedLocked && SelectedAffordable;

        /// <summary>
        /// The reason the 건조 시작 CTA is disabled (shown in red next to it), or null when it is
        /// enabled. Order: shipyard busy → level locked → materials short. No key table yet (client
        /// guard text pending localization); Korean placeholders match the reference design.
        /// </summary>
        public string IdleNote
        {
            get
            {
                if (!HasSelection)
                {
                    return null;
                }
                if (IsShipyardBusy)
                {
                    return "조선소가 다른 함선을 건조 중입니다";
                }
                if (SelectedLocked)
                {
                    return $"조선소 레벨이 부족합니다 (필요 Lv {SelectedReqLevel})";
                }
                if (!SelectedAffordable)
                {
                    return "자원이 부족합니다";
                }
                return null;
            }
        }

        /// <summary>
        /// Start building the selected ship via the shipyard port. Guarded to only fire when
        /// <see cref="CanBuildSelected"/> (idle + unlocked + affordable) — a doomed press is a no-op.
        /// On success the FleetBuildShip L2C refreshes FleetStore.Shipyard → ShipyardChanged, so the
        /// footer flips to building. Errors are toasted by the framework error path (no optimistic UI).
        /// </summary>
        public async UniTask BuildSelectedAsync()
        {
            if (!CanBuildSelected)
            {
                return;
            }
            await shipyardBackend.BuildShipAsync(selected);
        }

        /// <summary>
        /// Collect the finished build via the shipyard port. Guarded to only fire while something is
        /// building — the authority re-validates that the build time elapsed. On success FleetGetShip
        /// joins the new ship and advances shipyard exp/level → ShipyardChanged, so the footer returns
        /// to idle. Errors are toasted by the framework error path.
        /// </summary>
        public async UniTask CollectAsync()
        {
            if (!IsShipyardBusy)
            {
                return;
            }
            await shipyardBackend.GetShipAsync();
        }

        // ── Helpers ──────────────────────────────────────────────────────────────────────

        // Current wall-clock unix seconds. The build stamps are wall-clock unix seconds (server +
        // localbackend), so UtcNow unix seconds is the matching clock for the elapsed calc.
        private static long NowUnixSec()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        // Map a value into an integer percent [0,100] of max (for the FAKE stat mini-bars).
        private static int Percent(int value, int max)
        {
            if (max <= 0)
            {
                return 0;
            }
            int pct = (int)((value / (float)max) * 100f);
            if (pct < 0)
            {
                return 0;
            }
            return pct > 100 ? 100 : pct;
        }

        // Deterministic non-negative hash of (no, salt) for the FAKE per-ship stats/flavor. A stable
        // integer mix so a given ship always renders the same placeholder values across sessions.
        private static int StableHash(int no, int salt)
        {
            unchecked
            {
                int h = (no * 73856093) ^ (salt * 19349663);
                h ^= h >> 13;
                h *= unchecked((int)0x5bd1e995);
                h ^= h >> 15;
                return h & 0x7fffffff;
            }
        }

        /// <summary>One ship in the build catalog (real data).</summary>
        public sealed class ShipListEntryVm
        {
            public ShipNo ShipNo { get; }
            public string Name { get; }
            public int ReqLevel { get; }
            public bool Locked { get; }
            public bool Building { get; }

            public ShipListEntryVm(
                ShipNo shipNo, string name, int reqLevel, bool locked, bool building)
            {
                ShipNo = shipNo;
                Name = name;
                ReqLevel = reqLevel;
                Locked = locked;
                Building = building;
            }
        }

        /// <summary>One FAKE detail stat (label + display value + bar percent). Pending CMS columns.</summary>
        public readonly struct StatVm
        {
            public string Label { get; }
            public string DisplayValue { get; }
            public int Percent { get; }

            public StatVm(string label, string displayValue, int percent)
            {
                Label = label;
                DisplayValue = displayValue;
                Percent = percent;
            }
        }

        /// <summary>One required-material cell for the selected ship (real CMS + affordability).</summary>
        public readonly struct ShipMaterialVm
        {
            public int ItemNo { get; }
            public long Amount { get; }
            public string IconAddress { get; }
            public string Name { get; }
            public EItemGrade Grade { get; }
            public bool IsShort { get; }

            public ShipMaterialVm(
                int itemNo, long amount, string iconAddress, string name, EItemGrade grade,
                bool isShort)
            {
                ItemNo = itemNo;
                Amount = amount;
                IconAddress = iconAddress;
                Name = name;
                Grade = grade;
                IsShort = isShort;
            }
        }

        /// <summary>
        /// One 획득(acquire) reward cell for the selected ship. <see cref="IconAddress"/> null means
        /// the View renders a placeholder box (no texture): the built ship (no CMS art) or a missing
        /// Exp item. <see cref="ShowCount"/> gates whether <see cref="Amount"/> renders as a count.
        /// </summary>
        public readonly struct ShipRewardVm
        {
            public string Label { get; }
            public string IconAddress { get; }
            public EItemGrade Grade { get; }
            public long Amount { get; }
            public bool ShowCount { get; }

            public ShipRewardVm(
                string label, string iconAddress, EItemGrade grade, long amount, bool showCount)
            {
                Label = label;
                IconAddress = iconAddress;
                Grade = grade;
                Amount = amount;
                ShowCount = showCount;
            }
        }
    }
}
