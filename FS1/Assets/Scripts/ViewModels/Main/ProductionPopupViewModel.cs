using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Models;
using FS1.Network;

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
            public string IconAddress { get; }
            public EItemGrade Grade { get; }
            public int Amount { get; }
            public string Name { get; }
            // Tooltip text (localized category + flavor/description), so the shared
            // ItemTooltip can show the same card the storage popup does.
            public string TypeText { get; }
            public string Description { get; }

            public ItemSlot(
                string iconAddress, EItemGrade grade, int amount, string name,
                string typeText, string description)
            {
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
                        row.Image, row.ItemGrade, amount, row.Name,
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

        private FacilityId facilityId;
        private IFacilityStore facilityStore;
        private ICmsProvider cms;
        private ICrewStore crewStore;
        private IFacilityBackend facilityBackend;

        public string FacilityName { get; private set; }
        public bool HasFacility { get; private set; }
        public IReadOnlyList<RecipeView> Recipes { get; private set; } = new List<RecipeView>();
        // The facility's currently-selected production (facility.ProductionNo), or 0 when
        // none. A recipe row whose No matches this is shown as "생산 중".
        public int CurrentProductionNo { get; private set; }

        public void Initialize(
            FacilityId facilityId,
            IFacilityStore facilityStore,
            ICmsProvider cms,
            ICrewStore crewStore,
            IFacilityBackend facilityBackend)
        {
            this.facilityId = facilityId;
            this.facilityStore = facilityStore;
            this.cms = cms;
            this.crewStore = crewStore;
            this.facilityBackend = facilityBackend;

            Facility serverFacility = FindFacility(facilityId);
            if (serverFacility == null)
            {
                HasFacility = false;
                FacilityName = string.Empty;
                Recipes = new List<RecipeView>();
                CurrentProductionNo = 0;
                return;
            }

            HasFacility = true;
            CurrentProductionNo = serverFacility.ProductionNo.Value;
            CmsFacilityRow cmsRow = cms.GetFacility(serverFacility.No);
            FacilityName = cmsRow?.ItemNoRow?.Name ?? string.Empty;
            Recipes = cmsRow?.ProductionNoRows != null
                ? cmsRow.ProductionNoRows.Select(p => new RecipeView(p)).ToList()
                : new List<RecipeView>();
        }

        // The recipe the facility currently has selected (facility.ProductionNo), or null
        // when nothing is selected. Display-only — there is no production timer mechanic
        // yet, so the view shows the outputs statically.
        public RecipeView GetCurrentProduction()
        {
            Facility facility = FindFacility(facilityId);
            if (facility == null || facility.ProductionNo.Value == 0)
            {
                return null;
            }
            CmsProductionRow production = cms.GetProduction(facility.ProductionNo);
            return production != null ? new RecipeView(production) : null;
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

        public override void Dispose()
        {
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
