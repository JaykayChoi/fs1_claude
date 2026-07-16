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
        // All open the popup via IRewardPresentationService.ShowFromDiff(resp.Data.ItemDiff).
        public static readonly HashSet<Type> ShowsRewardPopup = new HashSet<Type>
        {
            typeof(FacilityGetAllProducedItems),
            typeof(TrackMainQuestReward),
            typeof(TradeSell),
            typeof(FacilityGetProducedItems),
            // Mail attachment claim grants items as a positive ItemDiff (mail_receive.go /
            // mail_receive_all.go), so claiming a mail's reward opens the 보상 획득 popup.
            typeof(MailReceive),
            typeof(MailReceiveAll),
            // auction/receiveProceeds: the ItemDiff is the settled sale proceeds (+gold, price
            // minus commission) — a player-facing GRANT, the direct TradeSell analogue.
            typeof(AuctionReceiveProceeds),
            // friend/helpFacility: the ItemDiff is the +1 heart (money-type) the helper EARNS for
            // helping a friend's facility — a player-facing GRANT, so it opens the reward popup.
            typeof(FriendHelpFacility),
            // guild/storageWithdraw: the ItemDiff is items moved OUT of the shared vault INTO the
            // caller's inventory (+, a grant to the player) — the direct GuildStorageDeposit inverse.
            typeof(GuildStorageWithdraw),
        };

        // Responses that carry an ItemDiff but deliberately do NOT open the reward popup.
        public static readonly HashSet<Type> NotRewarding = new HashSet<Type>
        {
            // user/expandTile: the ItemDiff is the tile-expansion COST (negative — the spent
            // currency). The gained territory rides NewHomesteadExpansionCount, not the ItemDiff,
            // so the diff must NOT pop the reward popup.
            typeof(ExpandTile),
            // crew/hire: the ItemDiff is the hire COST (negative). The hired crew is carried
            // in the response's Crew field (→ CrewStore.UpsertCrews), not the ItemDiff, so the
            // diff must NOT pop the reward popup.
            typeof(CrewHire),
            // guild/create: the ItemDiff is the guild creation COST (negative gold). The new guild
            // rides the Guild field, not the ItemDiff, so the diff must NOT pop the reward popup.
            typeof(GuildCreate),
            // guild/storageDeposit: the ItemDiff is items moved OUT of inventory INTO the shared
            // vault (negative — a spend from the player's side), so it must NOT pop the reward popup.
            typeof(GuildStorageDeposit),
            typeof(FacilityBuy),
            typeof(FacilityAddProducedCount),
            typeof(FacilityLevelUpStorage),
            typeof(FacilityStatus),
            typeof(TradeBuy),
            // town/invest: the ItemDiff is the invest COST (negative gold). The commerce gain rides
            // the response's Level/Exp/Accum fields, not the ItemDiff, so the diff must NOT pop the
            // reward popup.
            typeof(TownInvest),
            typeof(ItemLoadCargo),
            typeof(ItemUnloadCargo),
            typeof(ItemUnloadAllCargo),
            // fleet/buildShip: the ItemDiff is the build-material COST (negative). The built ship
            // is collected later via fleet/getShip (which carries no ItemDiff), so the buildShip
            // diff must NOT pop the reward popup.
            typeof(FleetBuildShip),
            // auction/register + reregister: the ItemDiff is the listing COST (negative — the
            // fee, plus the escrowed product on register). Nothing is acquired.
            typeof(AuctionRegister),
            typeof(AuctionReregister),
            // auction/buy: the ItemDiff is the PRICE paid (negative gold). The purchased product
            // arrives as a delivery mail, so the acquisition popup opens at MailReceive (already
            // in ShowsRewardPopup) — the buy diff itself must NOT pop it.
            typeof(AuctionBuy),
        };
    }
}
