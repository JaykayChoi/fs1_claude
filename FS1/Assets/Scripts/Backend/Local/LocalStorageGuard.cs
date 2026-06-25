#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Cms;

namespace FS1.Backend.Local
{
    // The localbackend storage-capacity gate — the pure-math mirror of go witem's storage gate
    // (UsedCapacity / GoodsNetIncreaseOf / CheckStorageCapacity in
    // lobbyd/world/witem/storage.go). It is the localbackend analog of go's pre-tx
    // ValidateOptionalDiff storage clause: each Goods-grant backend (Mail receive /
    // receiveAll, Cheat item, Track reward) calls Check BEFORE persisting, validating the
    // pending grant against the in-memory Secure* models (the items model's Goods amounts +
    // the facility model's placed-storage capacity) — NEVER a DB read, NEVER the display Store.
    //
    // The methods here are PURE static math (no models, no SQLite, no logging) so the editor
    // test runner can unit-test the boundary cases directly: used+net == capacity PASSES
    // (inclusive boundary, an over-by-one is the first failure), net <= 0 is always
    // GRANDFATHERED (a user already over capacity may still spend/exchange Goods, just not
    // gain more). The model-holding backend feeds the three quantities; the guard is the
    // single source of the rule so every grant site agrees.
    //
    // Goods-only by construction: both Used and Net filter on cms.GetItem(no).ItemType ==
    // Goods, so vault items (Money/Exp) and Material/unique rewards contribute 0 — exactly
    // like go's UsedCapacity / GoodsNetIncreaseOf, which only count ItemTypeGoods. A
    // capacity of 0 (no placed storage, or a level row missing) blocks ANY net-positive
    // Goods grant — matching go, where a placed storage IS required to gain Goods. The New-Game
    // ITEM SEED is exempt structurally: it writes Goods through LocalItemDatabase.SeedDefaults
    // (the New-Game composite tx), NOT through a grant backend, so it never reaches this gate —
    // the deliberate localbackend analog of go skipping the gate when the facility store is not yet
    // loaded at account creation (witem.ValidateOptionalDiff's loadedness guard). No explicit
    // seed-exemption branch is needed because no seed path calls Check.
    //
    // SERVER-PARITY: go/lobbyd/world/witem/storage.go#UsedCapacity — change both sides
    public static class LocalStorageGuard
    {
        // Total amount of Goods-type items currently owned, summed from the in-memory items
        // model (the localbackend mirror of go witem.UsedCapacity). Only stack rows whose CMS
        // ItemType == Goods are counted; vaults / facilities / crew / unique items are
        // excluded by the type filter. A missing CMS row (an unknown item_no) contributes 0.
        // Reads the Secure* model amounts (OwnedAmount deobfuscates), never the Store.
        public static long UsedGoods(LocalItemModel itemModel, ICmsProvider cms)
        {
            if (itemModel == null)
            {
                return 0;
            }
            long used = 0;
            foreach (int itemNo in itemModel.DistinctItemNos())
            {
                CmsItemRow row = cms.GetItem(itemNo);
                if (row == null || row.ItemType != EItemType.Goods)
                {
                    continue;
                }
                used += itemModel.OwnedAmount(itemNo);
            }
            return used;
        }

        // The NET change in Goods amount the pending grant describes — sum of the grant's
        // Goods increments (the localbackend mirror of go witem.GoodsNetIncreaseOf). Localbackend grant
        // dicts are increments only (a receive/cheat/reward never decrements through this
        // path), so this sums every grant whose item_no resolves to a Goods CMS row. A
        // non-Goods grant (Material reward, vault Money, unknown item_no) contributes 0, so a
        // mixed grant nets only its Goods portion — never spuriously gated.
        public static long NetGoodsDelta(IReadOnlyDictionary<int, long> grants, ICmsProvider cms)
        {
            if (grants == null)
            {
                return 0;
            }
            long net = 0;
            foreach (KeyValuePair<int, long> g in grants)
            {
                CmsItemRow row = cms.GetItem(g.Key);
                if (row == null || row.ItemType != EItemType.Goods)
                {
                    continue;
                }
                net += g.Value;
            }
            return net;
        }

        // The pure storage-gate predicate (the localbackend mirror of go witem.CheckStorageCapacity):
        // returns true (the grant is allowed) iff net <= 0 (grandfathered) OR used + net <=
        // capacity (the inclusive boundary — used+net == capacity passes). The model-holding
        // backend computes used via UsedGoods, net via NetGoodsDelta, and capacity via
        // LocalFacilityModel.PlacedStorageCapacity, then rejects StorageCapacityExceeded when
        // this returns false. Pure: no models / SQLite / logging, so it is unit-testable in the
        // editor runner without the async pool.
        public static bool Check(long used, long net, long capacity)
        {
            if (net <= 0)
            {
                return true;
            }
            return used + net <= capacity;
        }
    }
}
#endif
