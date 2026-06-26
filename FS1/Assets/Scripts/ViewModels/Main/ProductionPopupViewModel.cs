using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Models;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;

namespace FS1.ViewModels.Main
{
    /// <summary>
    /// Presentation model for the production-facility popup. Pure C# — reads the
    /// facility's recipes from CMS (<see cref="CmsFacilityRow.ProductionNoRows"/>) and the
    /// player's crews from <see cref="ICrewStore"/>, and drives crew assignment through
    /// <see cref="IFacilityBackend"/>. Holds no UI types; the view binds the exposed
    /// data and shared <c>ItemIconView</c> widgets to it.
    ///
    /// Recipes are a one-time CMS read (static data), so they are materialized in
    /// <see cref="Initialize"/>. Crew state is live (assignment mutates it), so it is
    /// recomputed from the store on demand via <see cref="BuildCrews"/> /
    /// <see cref="GetAssignedCrew"/> — the view re-reads them after each assign.
    /// </summary>
    public sealed class ProductionPopupViewModel : ViewModelBase
    {
        // One input or output of a recipe — exactly the fields the shared ItemIconView
        // needs (icon address resolved async by IItemIconService, rarity border, count).
        public readonly struct ItemSlot
        {
            // The item's CMS No — the combined-availability lookup key for the material-short
            // red check (IsMaterialShort). Carried on products too (harmless; the View only
            // runs the check on material slots).
            public ItemNo No { get; }
            public string IconAddress { get; }
            public EItemGrade Grade { get; }
            public int Amount { get; }
            public string Name { get; }
            // Tooltip text (localized category + flavor/description), so the shared
            // ItemTooltip can show the same card the storage popup does.
            public string TypeText { get; }
            public string Description { get; }

            public ItemSlot(
                ItemNo no, string iconAddress, EItemGrade grade, int amount, string name,
                string typeText, string description)
            {
                No = no;
                IconAddress = iconAddress;
                Grade = grade;
                Amount = amount;
                Name = name;
                TypeText = typeText;
                Description = description;
            }
        }

        // A single recipe row: materials (inputs) on the left of the » arrow, products
        // (outputs) on the right. Built from one CmsProductionRow.
        public sealed class RecipeView
        {
            // CmsProductionRow.No — used to flag the row that matches the facility's
            // currently-selected production (see CurrentProductionNo).
            public int No { get; }
            public int DurationSec { get; }
            public IReadOnlyList<ItemSlot> Materials { get; }
            public IReadOnlyList<ItemSlot> Products { get; }

            public RecipeView(CmsProductionRow production)
            {
                No = production.No;
                DurationSec = production.DurationSec;
                Materials = BuildSlots(production.MaterialItemNosRows, production.MaterialItemAmounts);
                Products = BuildSlots(production.ProductItemNosRows, production.ProductAmounts);
            }

            // Zip the parallel item-row / amount lists into ItemSlots. A missing amount
            // (shorter amount list) falls back to 0 rather than throwing on bad CMS data.
            private static List<ItemSlot> BuildSlots(List<CmsItemRow> rows, List<int> amounts)
            {
                var slots = new List<ItemSlot>();
                if (rows == null)
                {
                    return slots;
                }
                int amountCount = amounts?.Count ?? 0;
                for (int i = 0; i < rows.Count; i++)
                {
                    CmsItemRow row = rows[i];
                    if (row == null)
                    {
                        continue;
                    }
                    int amount = i < amountCount ? amounts[i] : 0;
                    slots.Add(new ItemSlot(
                        new ItemNo(row.No), row.Image, row.ItemGrade, amount, row.Name,
                        ResolveTypeText(row), ResolveDescription(row)));
                }
                return slots;
            }

            // Localized inventory category, shown as the tooltip's type subtitle (mirrors
            // the storage popup's type line).
            private static string ResolveTypeText(CmsItemRow row)
            {
                return CmsEx.GetLocalizedEnumText(
                    nameof(EInventoryCategory), (int)row.InventoryCategory);
            }

            // Prefer the dedicated tooltip description, falling back to the plain item
            // description, then empty — same precedence the storage tooltip uses.
            private static string ResolveDescription(CmsItemRow row)
            {
                if (!string.IsNullOrEmpty(row.TooltipDescriptionTextSource))
                {
                    return row.TooltipDescriptionText;
                }
                if (!string.IsNullOrEmpty(row.DescriptionTextSource))
                {
                    return row.DescriptionText;
                }
                return string.Empty;
            }
        }

        // Where a crew currently sits relative to THIS facility — drives the row's
        // status text and assign-button label.
        public enum CrewAssignStatus
        {
            Unassigned,
            AssignedHere,
            AssignedElsewhere,
        }

        // A crew row in the 동료 배치 tab (or the side-panel assigned slot). The icon comes
        // from the crew's representative item (CmsCrewRow.ItemNoRow).
        public sealed class CrewView
        {
            public CrewNo No { get; }
            public string Name { get; }
            public string IconAddress { get; }
            public EItemGrade Grade { get; }
            public CrewAssignStatus Status { get; }
            // Only meaningful when Status == AssignedElsewhere: the name of the OTHER
            // facility this crew is placed at (for the "{name}에 배치중" hint).
            public string OtherFacilityName { get; }

            public CrewView(
                CrewNo no, string name, string iconAddress, EItemGrade grade,
                CrewAssignStatus status, string otherFacilityName)
            {
                No = no;
                Name = name;
                IconAddress = iconAddress;
                Grade = grade;
                Status = status;
                OtherFacilityName = otherFacilityName;
            }
        }

        // A frame-time snapshot of the facility's production progress, computed from the
        // server-aligned clock. The View polls this each scheduler tick to drive the timer
        // bar + remaining-time label without touching the Store or the clock itself. The
        // produced COUNT is NOT here — it rides the 생산 완료 card's item-icon badge
        // (GetCompletedProducts); the timer shows only the live cycle's remaining time.
        public readonly struct ProductionDisplay
        {
            // True while a recipe is selected (production_no != 0) AND the producing clock
            // is set — i.e. there is a live cycle whose remaining time can be shown.
            public bool IsProducing { get; }
            // Progress toward the NEXT cycle, in [0, 1]. Drives the timer bar width.
            public float Fraction { get; }
            // Seconds until the next cycle completes. Shown as the mm:ss remaining-time label.
            public int RemainingSec { get; }

            public ProductionDisplay(bool isProducing, float fraction, int remainingSec)
            {
                IsProducing = isProducing;
                Fraction = fraction;
                RemainingSec = remainingSec;
            }
        }

        private FacilityId facilityId;
        private IFacilityStore facilityStore;
        private ICmsProvider cms;
        private ICrewStore crewStore;
        private IFacilityBackend facilityBackend;
        private IItemStore itemStore;
        // The first fleet's docked hold counts toward material availability when moored at home
        // (the 선창 fallback the authority draws from) — used only by the IsMaterialShort red check.
        private IFleetStore fleetStore;
        private IGameClock clock;
        // Subscription/disposal guards: the VM is re-created on every popup open AND every
        // locale change, with Dispose() called on the old one — so sub/unsub must be exactly
        // balanced and Dispose must be idempotent (a double-dispose is a no-op).
        private bool subscribed;
        private bool disposed;

        public string FacilityName { get; private set; }
        public bool HasFacility { get; private set; }
        public IReadOnlyList<RecipeView> Recipes { get; private set; } = new List<RecipeView>();
        // The recipe the player last pressed 생산 on (defaults to the running recipe). The
        // 생산 button passes its own recipe No directly, so this is informational state.
        public int SelectedProductionNo { get; private set; }

        // The facility's currently-SELECTED production recipe (facility.ProductionNo), read LIVE
        // from the store. This is the selected recipe regardless of crew — the View pairs it with
        // HasAssignedCrew to choose the produce-button label: selected + crew → "생산 중",
        // selected + no crew → "생산 대기", otherwise → "생산".
        public int CurrentProductionNo => FindFacility(facilityId)?.ProductionNo.Value ?? 0;

        // Whether a crew is currently assigned to this facility — the 2nd half of the producing
        // 2-AND (production_no AND assigned_crew_no). The View pairs it with CurrentProductionNo to
        // pick the produce-button label (생산 중 vs 생산 대기); GetProductionDisplay gates on it too.
        public bool HasAssignedCrew => (FindFacility(facilityId)?.AssignedCrewNo.Value ?? 0) != 0;

        // Accrued, collectable cycles (facility.produced_count). The 획득하기 button is enabled
        // iff this is positive.
        public int CurrentProducedCount => FindFacility(facilityId)?.ProducedCount ?? 0;
        public bool CanCollect => CurrentProducedCount > 0;

        // The recipe the accrued produced_count belongs to (facility.produced_production_no) —
        // STICKY, so it survives the active recipe stopping (production_no → 0 on a
        // material-exhaust / unassign). The changeProduction guard below reads it to allow the
        // D2 resume (re-selecting the same recipe the pending output belongs to).
        public int CurrentProducedProductionNo => FindFacility(facilityId)?.ProducedProductionNo.Value ?? 0;

        // Client-side pre-flight for 생산 (changeProduction): returns the ConstraintMessage key to
        // toast when pressing `productionNo` would be rejected by the go server/localbackend authority, or
        // null when the request is allowed. Mirrors the changeProduction guards so a doomed request
        // never leaves the client (the directive: block what the server would reject, don't round-
        // trip it into a server error toast). Two locally-decidable blocks:
        //   - the facility is ALREADY actively running this exact recipe (production_no ==
        //     productionNo) → "Loc_AlreadyProducing" (the server's FacilityAlreadyProducing).
        //   - there is uncollected output (produced_count > 0) AND this is a DIFFERENT recipe than
        //     the one the output belongs to (productionNo != produced_production_no) →
        //     "Loc_OutputUncollected" (collect first; the server's FacilityOutputUncollected).
        //     Re-selecting the SAME recipe the output belongs to is allowed — the D2 resume.
        // The elapsed-but-unsettled-cycle case (produced_count == 0 yet ≥1 cycle accrued) needs
        // crew+material+time the client does not fully model, so it is left to the authoritative
        // go server/localbackend guard (which now returns its own specific toast); this pre-flight covers
        // the two common, locally-decidable cases.
        public string GetChangeProductionBlockKey(int productionNo)
        {
            Facility facility = FindFacility(facilityId);
            if (facility == null)
            {
                // Unknown facility — let the backend reject (InvalidParam); nothing to localize.
                return null;
            }
            if (facility.ProductionNo.Value == productionNo)
            {
                return "Loc_AlreadyProducing";
            }
            if (facility.ProducedCount > 0 && facility.ProducedProductionNo.Value != productionNo)
            {
                return "Loc_OutputUncollected";
            }
            return null;
        }

        // Client-side material pre-flight for the 생산 button: true when the player can cover the
        // recipe's materials from the COMBINED homestead pool (warehouse stock + the first fleet's
        // docked 선창 hold — the same cargo fallback the authority draws from, mirroring the red
        // IsMaterialShort cue). A material-free recipe (e.g. cropland) is always true. The View
        // toasts the shared "재료 부족" message and blocks the changeProduction when this is false —
        // a recipe with no materials would only sit idle, so warn instead of silently setting it.
        public bool HasEnoughMaterialsForProduction(int productionNo)
        {
            if (productionNo == 0)
            {
                return true;
            }
            CmsProductionRow production = cms?.GetProduction(new ProductionNo(productionNo));
            if (production?.MaterialItemNosRows == null)
            {
                return true;
            }
            for (int i = 0; i < production.MaterialItemNosRows.Count; i++)
            {
                CmsItemRow materialRow = production.MaterialItemNosRows[i];
                if (materialRow == null)
                {
                    continue;
                }
                int required = i < production.MaterialItemAmounts.Count ? production.MaterialItemAmounts[i] : 0;
                if (IsMaterialShort(new ItemNo(materialRow.No), required))
                {
                    return false;
                }
            }
            return true;
        }

        // Client-side pre-flight for 획득하기 (getProducedItems): returns the ConstraintMessage key
        // to toast ONLY when not even one whole production cycle fits settlement storage. The
        // server (go get_produced_items.go + localbackend LocalFacilityBackend.GetProducedItemsAsync)
        // grants a storage-clamped PARTIAL FILL — the whole cycles that fit, leaving the rest — so a
        // collect that partially fits MUST be allowed through; only a storage too full for a single
        // cycle is a doomed request worth blocking here instead of a server-error toast. Returns
        // null when at least one cycle fits (or there is nothing to collect / pure non-Goods output).
        //
        // Mirrors HarvestAllRedDotChecker.WouldGrantSomething EXACTLY so the 획득 red dot (shown when
        // >=1 cycle fits) and this gate can never disagree: goodsPerCycle (the recipe's per-cycle
        // Goods amount, default-to-1 for a short ProductAmounts — PINNED to the server grant) must
        // fit headroom = Capacity − held Goods. Only EItemType.Goods count (Money/Exp/Item products
        // do not consume settlement storage — the same filter the server + IItemStore.GoodsAmountSum
        // use); pure non-Goods output is never gated.
        public string GetCollectBlockKey()
        {
            Facility facility = FindFacility(facilityId);
            if (facility == null || facility.ProducedCount <= 0 ||
                facility.ProducedProductionNo.Value == 0)
            {
                return null;
            }
            CmsProductionRow production = cms.GetProduction(facility.ProducedProductionNo);
            if (production == null)
            {
                return null;
            }

            long goodsPerCycle = 0;
            List<CmsItemRow> rows = production.ProductItemNosRows;
            if (rows != null)
            {
                int amountCount = production.ProductAmounts?.Count ?? 0;
                for (int i = 0; i < rows.Count; i++)
                {
                    CmsItemRow row = rows[i];
                    if (row == null || row.ItemType != EItemType.Goods)
                    {
                        continue;
                    }
                    int amount = i < amountCount ? production.ProductAmounts[i] : 1;
                    goodsPerCycle += amount;
                }
            }
            if (goodsPerCycle <= 0)
            {
                // Pure non-Goods output → storage never gates it.
                return null;
            }

            // max Goods capacity = the placed storage's Capacity (0 when none is placed — the
            // same source IItemStore-backed WarehouseCapacityText uses).
            long max = 0;
            int? level = facilityStore.PlacedStorageLevel;
            if (level != null)
            {
                CmsStorageLevelRow storageRow = cms.GetStorageLevel(level.Value);
                if (storageRow != null)
                {
                    max = storageRow.Capacity;
                }
            }
            // Block ONLY when not even one whole cycle fits — otherwise the server partial-fills
            // what fits and keeps the rest (do NOT require the FULL grant to fit).
            long headroom = max - itemStore.GoodsAmountSum;
            if (goodsPerCycle > headroom)
            {
                return "Loc_StorageFull";
            }
            return null;
        }

        // Raised whenever a bound store changes (the VM owns these subscriptions so the View
        // stays Store-free per CLIENT_RULE). The bool is the dirty-kind: true = the COMPANION
        // crew set changed (rebuild the crew list), false = only facility/item state changed
        // (refresh the card/recipe/collect, NOT the crew list — avoids resetting its scroll on
        // unrelated deltas). The companion list is derived from CrewStore, so its authoritative
        // invalidation is CrewStore.Loaded → Changed(true).
        public event Action<bool> Changed;

        public void Initialize(
            FacilityId facilityId,
            IFacilityStore facilityStore,
            ICmsProvider cms,
            ICrewStore crewStore,
            IFacilityBackend facilityBackend,
            IItemStore itemStore,
            IFleetStore fleetStore,
            IGameClock clock)
        {
            this.facilityId = facilityId;
            this.facilityStore = facilityStore;
            this.cms = cms;
            this.crewStore = crewStore;
            this.facilityBackend = facilityBackend;
            this.itemStore = itemStore;
            this.fleetStore = fleetStore;
            this.clock = clock;

            // Subscribe once here; Dispose unsubscribes. Balanced + idempotent so the
            // locale-recreate path (dispose old VM, new VM) never leaks a handler.
            Subscribe();

            Facility serverFacility = FindFacility(facilityId);
            if (serverFacility == null)
            {
                HasFacility = false;
                FacilityName = string.Empty;
                Recipes = new List<RecipeView>();
                SelectedProductionNo = 0;
                return;
            }

            HasFacility = true;
            SelectedProductionNo = serverFacility.ProductionNo.Value;
            CmsFacilityRow cmsRow = cms.GetFacility(serverFacility.No);
            FacilityName = cmsRow?.ItemNoRow?.Name ?? string.Empty;
            Recipes = cmsRow?.ProductionNoRows != null
                ? cmsRow.ProductionNoRows.Select(p => new RecipeView(p)).ToList()
                : new List<RecipeView>();
        }

        // The settled, collectable output to show in the 생산 완료 card: the products of
        // produced_production_no (the STICKY recipe the accrued produced_count belongs to —
        // it survives production_no → 0), each with Amount = produced_count × per-cycle product
        // amount (exactly what a collect will grant). Empty when nothing is collectable
        // (produced_count == 0), INDEPENDENT of whether production is currently active — so a
        // stopped facility still shows its uncollected output, and an actively-producing one
        // shows the card empty until its first cycle settles.
        public IReadOnlyList<ItemSlot> GetCompletedProducts()
        {
            Facility facility = FindFacility(facilityId);
            if (facility == null || facility.ProducedCount <= 0 ||
                facility.ProducedProductionNo.Value == 0)
            {
                return Array.Empty<ItemSlot>();
            }
            CmsProductionRow production = cms.GetProduction(facility.ProducedProductionNo);
            if (production == null)
            {
                return Array.Empty<ItemSlot>();
            }
            int count = facility.ProducedCount;
            var view = new RecipeView(production);
            var result = new List<ItemSlot>(view.Products.Count);
            foreach (ItemSlot p in view.Products)
            {
                result.Add(new ItemSlot(
                    p.No, p.IconAddress, p.Grade, p.Amount * count, p.Name, p.TypeText, p.Description));
            }
            return result;
        }

        // Display-only: true when the player cannot cover `required` of `itemNo` from the combined
        // homestead pool (warehouse stock + the first fleet's docked 선창 hold). Drives the red
        // recipe-material count in the View; it is NOT a purchase guard — the backend stays
        // authoritative (and performs the 선창 fallback draw itself). Off-home, the combined pool
        // collapses to warehouse stock, matching what the authority could actually consume.
        public bool IsMaterialShort(ItemNo itemNo, int required)
        {
            return HomesteadCargoAvailability.CombinedOwned(itemStore, fleetStore, cms, itemNo) < required;
        }

        // The crew currently assigned to THIS facility (facility.AssignedCrewNo), or null
        // when none. Used by the side-panel "배치된 동료" slot.
        public CrewView GetAssignedCrew()
        {
            Facility facility = FindFacility(facilityId);
            if (facility == null || facility.AssignedCrewNo.Value == 0)
            {
                return null;
            }
            CmsCrewRow crewRow = cms.GetCrew(facility.AssignedCrewNo);
            if (crewRow == null)
            {
                return null;
            }
            return BuildCrewView(facility.AssignedCrewNo, crewRow, CrewAssignStatus.AssignedHere, null);
        }

        // Live list of facility-assignable crews for the 동료 배치 tab. Only crews whose CMS
        // CrewAssignType is Facility are shown; each carries its current assignment status
        // relative to this facility so the view can render the right hint + button.
        public IReadOnlyList<CrewView> BuildCrews()
        {
            var result = new List<CrewView>();
            if (crewStore == null)
            {
                return result;
            }

            foreach (Crew crew in crewStore.Crews)
            {
                CmsCrewRow crewRow = cms.GetCrew(crew.No);
                if (crewRow == null || crewRow.CrewAssignType != ECrewAssignType.Facility)
                {
                    continue;
                }

                ulong assignedId = crew.AssignedId.Value;
                CrewAssignStatus status;
                string otherFacilityName = null;
                if (assignedId == 0)
                {
                    status = CrewAssignStatus.Unassigned;
                }
                else if (assignedId == facilityId.Value)
                {
                    status = CrewAssignStatus.AssignedHere;
                }
                else
                {
                    status = CrewAssignStatus.AssignedElsewhere;
                    otherFacilityName = ResolveFacilityName(assignedId);
                }

                result.Add(BuildCrewView(crew.No, crewRow, status, otherFacilityName));
            }
            return result;
        }

        // Assign this crew to the facility (or pass CrewNo 0 to clear the facility's crew).
        // The backend validates, persists, and publishes FacilityAssignCrew, which the
        // Crew/Facility stores ingest — so re-reading the stores after the await reflects
        // the new assignment.
        public async UniTask AssignAsync(CrewNo crewNo)
        {
            if (facilityBackend == null)
            {
                return;
            }
            await facilityBackend.AssignCrewAsync(facilityId, crewNo);
        }

        // Record which recipe the player pressed 생산 on (display state; the button passes
        // the recipe No to ChangeProductionAsync directly).
        public void SelectRecipe(int productionNo)
        {
            SelectedProductionNo = productionNo;
        }

        // facility/changeProduction — set the facility's active recipe. The View pre-empts the
        // common doomed cases (GetChangeProductionBlockKey) before calling this, but the backend
        // remains the authority: it validates and publishes FacilityChangeProduction, which
        // FacilityStore ingests (→ FacilityUpdated → Changed → the View re-renders). A residual
        // rejection (e.g. FacilityOutputUncollected on an elapsed-but-unsettled cycle the client
        // does not model) flows through the backend's standard error/toast path; we do NOT catch
        // and swallow it into a success, so the player is still told the specific reason.
        public async UniTask ChangeProductionAsync(int productionNo)
        {
            if (facilityBackend == null)
            {
                return;
            }
            await facilityBackend.ChangeProductionAsync(facilityId, new ProductionNo(productionNo));
        }

        // facility/getProducedItems — collect the accrued output. Returns the granted items as
        // display-ready RewardEntry values for the View to open the RewardPopup with (the VM
        // stays free of the View-owned RewardPopupFactory). Empty list on failure / nothing
        // granted (RewardPopupFactory.Open no-ops on empty, so a zero-grant collect is safe).
        public async UniTask<IReadOnlyList<FS1.Views.Reward.RewardEntry>> CollectAsync()
        {
            if (facilityBackend == null)
            {
                return Array.Empty<FS1.Views.Reward.RewardEntry>();
            }
            NetworkResponse<FacilityGetProducedItems> response =
                await facilityBackend.GetProducedItemsAsync(facilityId);
            if (!response.IsSuccess || response.Data?.ItemDiff == null)
            {
                return Array.Empty<FS1.Views.Reward.RewardEntry>();
            }
            return BuildRewardEntries(response.Data.ItemDiff);
        }

        // Frame-time production snapshot for the View's timer bar + remaining-time label. Reads
        // the server-aligned clock so the bar advances smoothly and stays anchored to the
        // server's settle authority. Returns an idle snapshot (IsProducing == false) unless the
        // producing 2-AND holds (a recipe is selected AND a crew is assigned) and the clock is
        // set — a recipe with no worker is not producing, so the timer stays idle.
        public ProductionDisplay GetProductionDisplay()
        {
            Facility facility = FindFacility(facilityId);
            if (facility == null
                || facility.ProductionNo.Value == 0
                || facility.AssignedCrewNo.Value == 0)
            {
                return new ProductionDisplay(false, 0f, 0);
            }
            long start = facility.ProducingStartUnixSec.Value;
            if (start == 0)
            {
                return new ProductionDisplay(false, 0f, 0);
            }
            CmsProductionRow production = cms.GetProduction(facility.ProductionNo);
            int duration = production?.DurationSec ?? 0;
            if (duration <= 0)
            {
                return new ProductionDisplay(true, 0f, 0);
            }

            double elapsed = clock.GetUnixSecondsPrecise() - start;
            if (elapsed < 0)
            {
                elapsed = 0;
            }
            // Fraction toward the next cycle. GetUnixSecondsPrecise is non-monotonic (a Pong can
            // step the clock backward), which would yield a negative or >1 fraction and a visually
            // broken bar — so clamp to [0, 1].
            double fraction = (elapsed % duration) / duration;
            if (fraction < 0)
            {
                fraction = 0;
            }
            else if (fraction > 1)
            {
                fraction = 1;
            }

            int remaining = duration - (int)(elapsed % duration);
            return new ProductionDisplay(true, (float)fraction, remaining);
        }

        // Map the granted item diff (positive amounts only) to display-ready RewardEntry values
        // via cms.GetItem — the proven mapping from MainViewModel.BuildClaimedRewardEntries.
        private List<FS1.Views.Reward.RewardEntry> BuildRewardEntries(List<Item> itemDiff)
        {
            var entries = new List<FS1.Views.Reward.RewardEntry>();
            if (itemDiff == null)
            {
                return entries;
            }
            foreach (Item item in itemDiff)
            {
                if ((long)item.Amount <= 0)
                {
                    continue;
                }
                CmsItemRow row = cms.GetItem(item.No);
                if (row == null)
                {
                    continue;
                }
                entries.Add(new FS1.Views.Reward.RewardEntry(
                    row.Image, row.Name, row.ItemGrade, (long)item.Amount));
            }
            return entries;
        }

        private void Subscribe()
        {
            if (subscribed)
            {
                return;
            }
            if (facilityStore != null)
            {
                facilityStore.FacilityUpdated += OnFacilityOrItemChanged;
            }
            if (itemStore != null)
            {
                itemStore.ItemsChanged += OnFacilityOrItemChanged;
            }
            if (crewStore != null)
            {
                crewStore.Loaded += OnCrewsChanged;
            }
            subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!subscribed)
            {
                return;
            }
            if (facilityStore != null)
            {
                facilityStore.FacilityUpdated -= OnFacilityOrItemChanged;
            }
            if (itemStore != null)
            {
                itemStore.ItemsChanged -= OnFacilityOrItemChanged;
            }
            if (crewStore != null)
            {
                crewStore.Loaded -= OnCrewsChanged;
            }
            subscribed = false;
        }

        // Facility/item state changed — refresh the card/recipe/collect, but NOT the crew list.
        private void OnFacilityOrItemChanged()
        {
            Changed?.Invoke(false);
        }

        // The crew cache changed (assign/unassign/displace, or a full crew reload). CrewStore.Loaded
        // fires AFTER CrewStore applied the change, so a rebuild driven by this is always fresh —
        // this is the fix for the "just-assigned crew row disappears" race (the rebuild no longer
        // runs against a half-applied snapshot from an unrelated store event).
        private void OnCrewsChanged()
        {
            Changed?.Invoke(true);
        }

        public override void Dispose()
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            Unsubscribe();
        }

        private Facility FindFacility(FacilityId id)
        {
            if (facilityStore == null)
            {
                return null;
            }
            return facilityStore.Facilities.FirstOrDefault(f => f.Id.Value == id.Value);
        }

        // Resolve the localized name of the facility a crew is placed at, given its
        // instance id. Returns empty when the facility or its CMS row is missing.
        private string ResolveFacilityName(ulong facilityInstanceId)
        {
            Facility other = facilityStore.Facilities
                .FirstOrDefault(f => f.Id.Value == facilityInstanceId);
            if (other == null)
            {
                return string.Empty;
            }
            CmsFacilityRow row = cms.GetFacility(other.No);
            return row?.ItemNoRow?.Name ?? string.Empty;
        }

        private static CrewView BuildCrewView(
            CrewNo no, CmsCrewRow crewRow, CrewAssignStatus status, string otherFacilityName)
        {
            CmsItemRow item = crewRow.ItemNoRow;
            string name = item?.Name ?? string.Empty;
            string iconAddress = item?.Image;
            EItemGrade grade = item?.ItemGrade ?? EItemGrade.Common;
            return new CrewView(no, name, iconAddress, grade, status, otherFacilityName);
        }
    }
}
