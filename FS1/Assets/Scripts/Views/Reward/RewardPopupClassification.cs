using System;
using System.Collections.Generic;
using FS1.Network.L2C;

namespace FS1.Views.Reward
{
    // SINGLE authoritative classification of every L2C response that carries an `ItemDiff`
    // field, split into the two intents an ItemDiff can have. This is the source of truth
    // the reflection guard test (RunRewardPopupGuardTests) checks AND the docs
    // (CLIENT_RULE / NETWORK_FRAMEWORK maintained list) point to — list and test cannot
    // drift because there is exactly ONE list.
    //
    // Anti-omission contract: a NEW L2C response that adds an `ItemDiff` field MUST be added
    // to exactly one of these sets, or the guard test fails. This forces a deliberate
    // decision ("does this grant warrant the 보상 획득 popup?") on every future endpoint
    // instead of silently skipping it.
    //
    // Why classify by intent, not just "has ItemDiff": an ItemDiff is a signed delta. A
    // grant (quest reward, harvest-all) is a positive acquisition worth celebrating; a COST
    // (facility buy / produced-count spend) is a negative delta that must NOT pop a reward
    // popup. ShowsRewardPopup = the grant sites; NotRewarding = the diff-bearing responses
    // that are costs / non-celebratory and deliberately open nothing.
    public static class RewardPopupClassification
    {
        // Responses whose ItemDiff is a player-facing GRANT shown in the reward popup.
        //  - FacilityGetAllProducedItems: harvest-all aggregate grant (OnHarvestAllClicked).
        //  - TrackMainQuestReward: main-quest reward claim grant (ClaimMainQuestAsync).
        // Both open the popup via IRewardPresentationService.ShowFromDiff(resp.Data.ItemDiff).
        public static readonly HashSet<Type> ShowsRewardPopup = new HashSet<Type>
        {
            typeof(FacilityGetAllProducedItems),
            typeof(TrackMainQuestReward),
        };

        // Responses that carry an ItemDiff but deliberately do NOT open the reward popup.
        //  - FacilityBuy: ItemDiff is the material COST (negative amounts) consumed to buy.
        //  - FacilityGetProducedItems: single-facility collect — ingested as inventory state,
        //    not surfaced as a celebratory grant (only harvest-all pops).
        //  - FacilityAddProducedCount: ItemDiff is the material COST spent to start/continue
        //    production, not a grant.
        //  - FacilityLevelUpStorage: ItemDiff is the material COST to level up storage.
        //  - FacilityStatus: ItemDiff is the login batch-settlement delta (materials consumed
        //    settling production while away) — a status snapshot, not a player-facing reward.
        //  - TradeBuy: ItemDiff is the gold COST of the purchase (negative), not a reward —
        //    the same grant-vs-cost class as FacilityBuy (the bought goods land in fleet cargo,
        //    never in the inventory the reward popup celebrates).
        //  - ItemLoadCargo: ItemDiff is the itemstore COST (goods leave the warehouse for the
        //    fleet's cargo) — a player-initiated move, not a reward.
        //  - ItemUnloadCargo / ItemUnloadAllCargo: ItemDiff is a grant back INTO the itemstore,
        //    but it is the player moving their OWN goods out of cargo (a 하역 move), not a
        //    server-granted reward — so it deliberately opens no popup.
        public static readonly HashSet<Type> NotRewarding = new HashSet<Type>
        {
            typeof(FacilityBuy),
            typeof(FacilityGetProducedItems),
            typeof(FacilityAddProducedCount),
            typeof(FacilityLevelUpStorage),
            typeof(FacilityStatus),
            typeof(TradeBuy),
            typeof(ItemLoadCargo),
            typeof(ItemUnloadCargo),
            typeof(ItemUnloadAllCargo),
        };
    }
}
