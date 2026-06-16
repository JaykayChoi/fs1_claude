using System.Collections.Generic;
using FS1.Cms;
using FS1.Factories;
using FS1.Network;
using FS1.Views.Reward;

namespace FS1.Models.Application
{
    // Single entry point for "show the reward-acquired (보상 획득) popup from a server-granted
    // ItemDiff". Both reward-popup call sites — the main-quest reward claim
    // (MainViewModel.ClaimMainQuestAsync) and harvest-all (MainViewModel.OnHarvestAllClicked) —
    // route through ShowFromDiff so the diff→RewardEntry mapping and the open lives in ONE
    // place instead of being duplicated per call site.
    //
    // Why an Application Service and not transport dispatch: per CLIENT_RULE layering the
    // transport (NetworkClientBase) only republishes payloads as events and must NEVER open
    // UI. The DECISION to open the reward popup is per-callsite (a quest claim and a
    // harvest-all both grant items, but a facility-buy ItemDiff is a COST, not a reward — it
    // must not pop). So the open stays in the VM/Service layer; this service is the shared
    // mapper+opener those callers invoke.
    //
    // The popup ALWAYS renders the server-granted ItemDiff (the authoritative grant), never
    // CMS reward rows — the server is the source of truth for what was actually awarded
    // (caps, storage-full partials, etc.). See RewardPopupClassification for which L2C
    // responses are reward-popup sites (guarded by RunRewardPopupGuardTests).
    public interface IRewardPresentationService
    {
        // Map the server-granted ItemDiff (positive-amount co.Item rows) to reward-popup
        // entries and open the popup. A null / empty / all-non-positive diff opens nothing
        // (returns false) so the caller can release any presentation latch it set. Returns
        // true when the popup was opened with at least one entry.
        bool ShowFromDiff(IReadOnlyList<Item> itemDiff);
    }

    public sealed class RewardPresentationService : IRewardPresentationService
    {
        private readonly ICmsProvider cmsProvider;
        private readonly RewardPopupFactory rewardPopupFactory;

        public RewardPresentationService(ICmsProvider cmsProvider, RewardPopupFactory rewardPopupFactory)
        {
            this.cmsProvider = cmsProvider;
            this.rewardPopupFactory = rewardPopupFactory;
        }

        public bool ShowFromDiff(IReadOnlyList<Item> itemDiff)
        {
            List<RewardEntry> entries = BuildRewardEntries(itemDiff);
            if (entries.Count == 0)
            {
                return false;
            }
            rewardPopupFactory.Open(entries);
            return true;
        }

        // Generalized from MainViewModel.BuildHarvestRewardEntries: map granted co.Item rows
        // to reward-popup entries, resolving icon address / localized name / grade / category
        // type text / tooltip description from CMS (mirrors StoragePopupViewModel). Rows whose
        // CMS item is missing, or with a null / non-positive amount, are skipped defensively —
        // a reward popup only celebrates positive grants.
        private List<RewardEntry> BuildRewardEntries(IReadOnlyList<Item> itemDiff)
        {
            var entries = new List<RewardEntry>();
            if (itemDiff == null)
            {
                return entries;
            }
            foreach (Item item in itemDiff)
            {
                if (item == null || item.Amount == null || item.Amount.Value <= 0)
                {
                    continue;
                }
                CmsItemRow row = cmsProvider.GetItem(item.No);
                if (row == null)
                {
                    continue;
                }
                string typeText = CmsEx.GetLocalizedEnumText(
                    nameof(EInventoryCategory), (int)row.InventoryCategory);
                entries.Add(new RewardEntry(
                    row.Image, row.Name, row.ItemGrade, item.Amount.Value,
                    typeText, ResolveItemDescription(row)));
            }
            return entries;
        }

        // Prefer the dedicated tooltip description, falling back to the plain item
        // description, then empty (mirrors StoragePopupViewModel.ResolveItemDescription).
        private static string ResolveItemDescription(CmsItemRow row)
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
}
