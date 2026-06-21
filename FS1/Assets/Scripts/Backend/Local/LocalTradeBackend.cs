#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Backend.Dto;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // Trade (교역소) domain offline backend — the offline authority for buying/selling goods
    // between the itemstore gold currency and the FirstFleet's cargo hold. It implements
    // ITradeBackend (GetPortStatus / Buy / Sell) and is the offline twin of the go handlers
    // route/trade/{port_status,buy,sell}.go.
    //
    // PURE COMPOSITION — no own table, no own Secure* model, no ILocalStatusLoader. Trade owns
    // no persisted state of its own: it validates against and mutates the SHARED LocalItemModel
    // (the gold stack) + LocalFleetModel (the FirstFleet's cargo), the same DI singletons the
    // Item/Fleet loaders populate — exactly like LocalCargoBackend (never a Store). The freshness
    // guard reads BOTH models' LoadedForSaveId. There is no facilityModel here — trade never
    // touches storage (the bought goods ride cargo, not the warehouse).
    //
    // ECONOMY VIA AN INJECTED SEAM — all price/percent/buyableCount reads go through
    // IOfflineTradeEconomy (the byte-identical mirror of go genv.TradeStore), so the future 시세
    // system is a one-binding swap with no change here.
    //
    // The flow mirrors the go handlers and the LocalCargoBackend pattern exactly: validate every
    // gate against the in-memory models BEFORE the first await (the tx), persist in ONE tx (the
    // trade DB's composite gold+fleets write), then AFTER commit (main thread via the resumed
    // SyncContext) mutate the models, refresh the backup, and publish the L2C event AND — because
    // offline publishing bypasses NetworkClientBase.DispatchResponseEffects (the LOCALBACKEND.md
    // GOTCHA) — the matching ItemDiffEvent so ItemStore updates (a buy's negative gold delta, a
    // sell's positive gold delta). NO ItemStatusEvent (LocalCargoBackend publishes only
    // ItemDiffEvent — match it). NO TrackDiff: the server trade accumulates none (a cargo
    // buy/sell credits/debits the hold, not the inventory GetItem hook — buy.go/sell.go build a
    // no-op trackDiff for response symmetry only), so offline emits none either (server parity).
    //
    // Reject codes mirror the go handlers, SPECIFIC reason per gate (handle:toast — the player is
    // told why, the game never closes): count <= 0 / unknown port-or-goods / goods-not-in-market
    // → InvalidParam; moving (not docked) fleet → PortTooFar; price drift → TradePriceChanged;
    // cargo overflow → FleetCargoFull; gold short → InsufficientItem (buy); cargo slot missing or
    // short → TradeNoCargo (sell). InvalidState is reserved for the offline-only guards with no
    // routine-rejection analogue — the freshness guard (stale/never-loaded model) and the FirstFleet
    // nil / tx-throw paths.
    public sealed class LocalTradeBackend : ITradeBackend
    {
        private readonly LocalBackend backend;
        private readonly ILocalTradeDatabase db;
        private readonly NetworkEventBus eventBus;
        private readonly ICmsProvider cms;

        // The SHARED in-memory itemstore model (the SAME DI singleton LocalItemBackend loads).
        // Trade spends/credits the GOLD stack against it: buy validates gold sufficiency + spends,
        // sell credits the proceeds. NEVER `new`d here — validated against, never the Store.
        private readonly LocalItemModel itemModel;

        // The SHARED in-memory fleet model (the SAME DI singleton LocalFleetBackend loads, which
        // also owns the fleet's cargo manifest). Trade reads/mutates the FirstFleet's cargo through
        // it (ParseCargoSlots / ApplyCargo), validates the docked gate (IsMoving), and publishes
        // the updated Fleet DTO.
        private readonly LocalFleetModel fleetModel;

        // The economy seam — all price/percent/buyableCount reads (the byte-identical mirror of
        // go genv.TradeStore). The future-swap point for a real Secure* 시세 economy.
        private readonly IOfflineTradeEconomy economy;

        // Serializes the WHOLE of each mutation (validate → tx → mutate → publish) on this
        // instance, exactly like LocalCargoBackend.mutationLock. Both the gold stack and the cargo
        // are validated BEFORE the first await and mutated AFTER commit, so without this lock two
        // overlapping calls (a rapid double-click while the first awaits its tx) could both validate
        // the same pre-state and both commit. ONE lock for all methods because they share the same
        // item + fleet models.
        private readonly System.Threading.SemaphoreSlim mutationLock =
            new System.Threading.SemaphoreSlim(1, 1);

        // The hard-coded total cargo capacity (sum of all slot amounts) — the offline mirror of
        // genv.FleetCargoMax (100). Kept in lockstep with the server constant (and with
        // LocalCargoBackend.FleetCargoMax).
        private const long FleetCargoMax = 100;

        public LocalTradeBackend(
            LocalBackend backend, ILocalTradeDatabase db, NetworkEventBus eventBus,
            ICmsProvider cms, LocalItemModel itemModel, LocalFleetModel fleetModel,
            IOfflineTradeEconomy economy)
        {
            this.backend = backend;
            this.db = db;
            this.eventBus = eventBus;
            this.cms = cms;
            this.itemModel = itemModel;
            this.fleetModel = fleetModel;
            this.economy = economy;
        }

        // trade/port_status — READ-ONLY 시세 fetch. Faithful mirror of go handlePortStatus +
        // computePortGoods. No mutation, no tx: resolve the port (unknown → InvalidParam), walk
        // its tradable goods, build the port_goods list through the economy seam, and publish
        // L2C.TradePortStatus so TradeStore updates itself. An empty market (port sells nothing
        // tradable) yields an empty goods list — not an error.
        public async UniTask<NetworkResponse<TradePortStatus>> GetPortStatusAsync(
            PortNo portNo,
            Action<TradePortStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                CmsPortRow port = cms.GetPort(portNo);
                if (port == null)
                {
                    return RejectPortStatus(EErrorCode.InvalidParam, onError);
                }

                var result = new TradePortStatus
                {
                    PortNo = portNo,
                    Goods = ComputePortGoods(port),
                };
                eventBus.Publish<TradePortStatus>(result);
                onSuccess?.Invoke(result);
                return new NetworkResponse<TradePortStatus> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // trade/buy — purchase `count` of `goodsNo` at the displayed `price`, debiting gold from
        // the itemstore and crediting the goods to the FirstFleet cargo. Faithful mirror of go
        // handleBuy. Gates IN ORDER (each its own reject code, no state mutated until all pass).
        public async UniTask<NetworkResponse<TradeBuy>> BuyAsync(
            PortNo portNo, GoodsNo goodsNo, int price, int count,
            Action<TradeBuy> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) param — count <= 0 → InvalidParam (go buy gate 1).
                if (count <= 0)
                {
                    return RejectBuy(EErrorCode.InvalidParam, onError);
                }

                // (2) Freshness guard (LOCALBACKEND.md G1) on BOTH shared models — a buy
                // validates/mutates the gold stack AND the fleet cargo. The offline-only
                // InvalidState reject (go's genv is always live).
                if (!ModelsFresh())
                {
                    return RejectBuy(EErrorCode.InvalidState, onError);
                }

                // (3) cms — unknown port / goods → InvalidParam (go buy gate 3).
                CmsPortRow port = cms.GetPort(portNo);
                if (port == null)
                {
                    return RejectBuy(EErrorCode.InvalidParam, onError);
                }
                CmsGoodsRow goods = cms.GetGoods(goodsNo);
                if (goods == null)
                {
                    return RejectBuy(EErrorCode.InvalidParam, onError);
                }

                // (4) fleet — the SINGLE active fleet is the offline FirstFleet (go
                // wfleet.FirstFleet). nil = unseeded fleet store → InvalidState (go buy gate 4).
                if (!fleetModel.TryGetFirstEntry(out FleetModelEntry fleet))
                {
                    return RejectBuy(EErrorCode.InvalidState, onError);
                }

                // (5) docked — a moving fleet rejects PortTooFar. NOTE: this checks the STATIONARY
                // arm ONLY (IsMoving), matching the LocalCargoBackend precedent; it deliberately
                // omits go IsFleetDockedAtPort's RoughPortDistance(fleet, port) <= 4.0 clause, so
                // offline a stationary fleet can trade at a port it is not adjacent to. Accepted for
                // single-player offline (within the cheat ceiling — gold / capacity / price are still
                // gated, so nothing is created from nothing). If ever tightened, do it across Cargo +
                // Trade together via a shared LocalFleetModel docked-at-port helper (see first_fleet.go).
                if (fleetModel.IsMoving(fleet))
                {
                    return RejectBuy(EErrorCode.PortTooFar, onError);
                }

                // (6) market — the goods must be tradable AND actually sold at THIS port (go buy
                // gate 6: !goods.IsTradable || !slices.Contains(port.MarketItemNos, goods.ItemNo)).
                if (!goods.IsTradable || !port.MarketItemNos.Contains(goods.ItemNo))
                {
                    return RejectBuy(EErrorCode.InvalidParam, onError);
                }

                // (7) buyableCount — NO-OP this pass (go buy gate 7 is a TODO no-op). Intentionally
                // not gated offline either.

                // (8) price — the economy price is authoritative; a drifted client price rejects
                // (go buy gate 8 → CodeTradePriceChanged). The SAME serverPrice is reused for the
                // gold cost so the charged price can never disagree with the validated price.
                int serverPrice = economy.GetPrice(goodsNo);
                if (price != serverPrice)
                {
                    return RejectBuy(EErrorCode.TradePriceChanged, onError);
                }

                // (9) capacity — total cargo (sum of amounts) must not exceed FleetCargoMax after
                // this buy → FleetCargoFull (go buy gate 9).
                List<CargoSlot> slots = fleetModel.ParseCargoSlots(fleet);
                long cargoTotal = 0;
                foreach (CargoSlot s in slots)
                {
                    cargoTotal += s.Amount;
                }
                if (cargoTotal + count > FleetCargoMax)
                {
                    return RejectBuy(EErrorCode.FleetCargoFull, onError);
                }

                // (10) gold — the itemstore gold stack must cover price*count → else
                // InsufficientItem (go buy gate 10). Validated against the Secure* items model.
                int goldItemNo = (int)ItemNoGold.Value;
                long goldCost = (long)serverPrice * count;
                if (!itemModel.HasStack(goldItemNo, goldCost))
                {
                    return RejectBuy(EErrorCode.InsufficientItem, onError);
                }

                // Build the post-purchase cargo off a COPY (no model mutation until the tx commits).
                // The destination slot's AverageCost blends from the serverPrice (the acquisition
                // cost basis for future sells — go MergeCargo / CargoCostBlend). mergeCargo parity.
                MergeCargoSlot(slots, goods.ItemNo, count, serverPrice);
                string newCargoJson = LocalFleetModel.MarshalCargoSlots(slots);

                long userId = backend.ActiveSaveId.Value.Value;

                // (11) Persist (the FIRST await) — gold debit + fleet cargo UPDATE in ONE atomic
                // tx. On a DB throw, reject InvalidState — the models are still untouched (mutated
                // only after commit), so model == DB holds.
                try
                {
                    await db.SaveBuyAsync(userId, fleet.FleetIdx, goldItemNo, goldCost, newCargoJson);
                }
                catch
                {
                    return RejectBuy(EErrorCode.InvalidState, onError);
                }

                // (12) After commit (main thread via the resumed SyncContext): deduct the gold from
                // the itemstore (SpendStack changes amount only — gold average_cost left at 0),
                // apply the new cargo manifest to the fleet, refresh the write-driven backup once
                // per committed tx, then publish.
                ItemModelEntry spent = itemModel.SpendStack(goldItemNo, goldCost);
                fleetModel.ApplyCargo(fleet, slots);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                // The gold consume delta (NEGATIVE amount) — the offline ItemDiffEvent bridge
                // (DispatchResponseEffects does not run offline; spends → negative deltas matched
                // by Id). Built from the spent gold entry's identity/display fields.
                List<Item> itemDiff = BuildGoldDiff(spent, -goldCost);

                // Wire-shape Fleet DTO (go ToProtoFleet parity), NOT the internal calculator-feed
                // ToDto. A trade only ever runs on a DOCKED (stationary) fleet, so ToWireDto takes
                // the stationary short-circuit and never touches the tilemap — null is safe.
                Fleet fleetDto = fleetModel.ToWireDto(fleet, null);
                var result = new TradeBuy
                {
                    PortNo = portNo,
                    Fleet = fleetDto,
                    ItemDiff = itemDiff,
                    Goods = ComputePortGoods(port),
                };
                eventBus.Publish<TradeBuy>(result);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                onSuccess?.Invoke(result);

                return new NetworkResponse<TradeBuy> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // trade/sell — sell `count` of `goodsNo` from the FirstFleet cargo at `price`, the inverse
        // of buy: cargo → gold CREDIT. Faithful mirror of go handleSell.
        public async UniTask<NetworkResponse<TradeSell>> SellAsync(
            PortNo portNo, GoodsNo goodsNo, int price, int count,
            Action<TradeSell> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) param — count <= 0 → InvalidParam (go sell gate 1).
                if (count <= 0)
                {
                    return RejectSell(EErrorCode.InvalidParam, onError);
                }

                // (2) Freshness guard on both shared models.
                if (!ModelsFresh())
                {
                    return RejectSell(EErrorCode.InvalidState, onError);
                }

                // (3) cms — unknown port / goods → InvalidParam (go sell gate 3).
                CmsPortRow port = cms.GetPort(portNo);
                if (port == null)
                {
                    return RejectSell(EErrorCode.InvalidParam, onError);
                }
                CmsGoodsRow goods = cms.GetGoods(goodsNo);
                if (goods == null)
                {
                    return RejectSell(EErrorCode.InvalidParam, onError);
                }

                // (4) fleet (FirstFleet) — nil → InvalidState (go sell gate 4).
                if (!fleetModel.TryGetFirstEntry(out FleetModelEntry fleet))
                {
                    return RejectSell(EErrorCode.InvalidState, onError);
                }

                // (5) docked — a moving fleet rejects PortTooFar (stationary arm only; see
                // BuyAsync gate 5 on the deliberately-omitted distance clause).
                if (fleetModel.IsMoving(fleet))
                {
                    return RejectSell(EErrorCode.PortTooFar, onError);
                }

                // (6) market — tradable only; selling is deliberately NOT port-restricted (go sell
                // gate 6): a fleet may sell ANY tradable cargo at ANY docked port, regardless of
                // whether this port's market buys it. Buy stays port-restricted (BuyAsync gate 6
                // keeps the port.MarketItemNos.Contains check) — you can only purchase what a port
                // stocks. `port` is still resolved above for the docked gate.
                if (!goods.IsTradable)
                {
                    return RejectSell(EErrorCode.InvalidParam, onError);
                }

                // (7) cargo — the fleet must hold `count` of this goods' backing item. Cargo holds
                // at most one slot per ItemNo (MergeCargo dedups), so this is a single-slot lookup.
                // Absent or short → CodeTradeNoCargo (go sell gate 7, a recoverable mis-tap toast).
                List<CargoSlot> slots = fleetModel.ParseCargoSlots(fleet);
                CargoSlot slot = FindSlot(slots, goods.ItemNo);
                if (slot == null || slot.Amount < count)
                {
                    return RejectSell(EErrorCode.TradeNoCargo, onError);
                }

                // (8) price — the economy price is authoritative; a drifted client price rejects
                // (go sell gate 8 → CodeTradePriceChanged). The SAME serverPrice is reused for the
                // gold credit so the credited price can never disagree with the validated price.
                int serverPrice = economy.GetPrice(goodsNo);
                if (price != serverPrice)
                {
                    return RejectSell(EErrorCode.TradePriceChanged, onError);
                }

                // Build the post-sale cargo off a COPY (no model mutation until the tx commits).
                // DecrementSlot preserves AverageCost on the remaining units (a sale never reblends
                // cost basis) and drops a slot reduced to exactly 0 — genv.DecrementCargo parity.
                DecrementSlot(slots, goods.ItemNo, count);
                string newCargoJson = LocalFleetModel.MarshalCargoSlots(slots);

                long userId = backend.ActiveSaveId.Value.Value;
                int goldItemNo = (int)ItemNoGold.Value;
                long goldCredit = (long)serverPrice * count;

                // (9) Persist (the FIRST await) — gold credit (amount only, no average_cost write)
                // + fleet cargo UPDATE in ONE atomic tx. On a DB throw, reject InvalidState (models
                // untouched).
                try
                {
                    await db.SaveSellAsync(userId, fleet.FleetIdx, goldItemNo, goldCredit, newCargoJson);
                }
                catch
                {
                    return RejectSell(EErrorCode.InvalidState, onError);
                }

                // (10) After commit: credit the gold into the itemstore WITHOUT changing its
                // average_cost, apply the new cargo manifest, refresh the backup, then publish.
                // SpendStack(goldItemNo, -goldCredit) is a pure amount += on the gold stack: it
                // mutates amount only and leaves average_cost untouched (gold stays cost 0), exactly
                // the credit semantics needed — a positive grant via ApplyGrantWithCost would stamp
                // an absolute average_cost and corrupt the gold row. Returns the entry for the diff.
                ItemModelEntry credited = itemModel.SpendStack(goldItemNo, -goldCredit);
                fleetModel.ApplyCargo(fleet, slots);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                // The gold credit delta (POSITIVE amount) — the offline ItemDiffEvent bridge.
                List<Item> itemDiff = BuildGoldDiff(credited, goldCredit);

                // Wire-shape Fleet DTO (stationary short-circuit — see BuyAsync).
                Fleet fleetDto = fleetModel.ToWireDto(fleet, null);
                var result = new TradeSell
                {
                    PortNo = portNo,
                    Fleet = fleetDto,
                    ItemDiff = itemDiff,
                    Goods = ComputePortGoods(port),
                };
                eventBus.Publish<TradeSell>(result);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                onSuccess?.Invoke(result);

                return new NetworkResponse<TradeSell> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // Both shared models a trade touches must have been loaded for the currently active save —
        // the offline freshness guard (LOCALBACKEND.md G1). A trade validates/mutates the gold
        // stack (itemModel) AND the fleet cargo (fleetModel). SaveId's == lifts to nullable, so
        // null (never-loaded) and mismatch (stale) both fail. No facility model — trade never
        // touches storage.
        private bool ModelsFresh()
        {
            SaveId? active = backend.ActiveSaveId;
            return itemModel.LoadedForSaveId != null
                && itemModel.LoadedForSaveId == active
                && fleetModel.LoadedForSaveId != null
                && fleetModel.LoadedForSaveId == active;
        }

        // Builds the port's 시세 list — the offline mirror of go computePortGoods, the single walk
        // shared by GetPortStatus / Buy / Sell so all three return an IDENTICAL goods set for the
        // same port (the client keys port_goods off the response). Walks the existing CMS link
        // chain: port.MarketItemNosRows are item rows, and one item maps to MULTIPLE goods rows
        // (1:N via CmsItemRow.GoodsNoRows), so we emit one PortGoods per TRADABLE goods row.
        // Price/percent/buyableCount read through the economy seam. A port with no tradable goods
        // yields an empty list.
        private List<PortGoods> ComputePortGoods(CmsPortRow port)
        {
            var goods = new List<PortGoods>();
            foreach (CmsItemRow itemRow in port.MarketItemNosRows)
            {
                if (itemRow == null)
                {
                    continue;
                }
                foreach (CmsGoodsRow goodsRow in itemRow.GoodsNoRows)
                {
                    if (goodsRow == null || !goodsRow.IsTradable)
                    {
                        continue;
                    }
                    GoodsNo no = goodsRow.GetCmsType();
                    goods.Add(new PortGoods
                    {
                        GoodsNo = no,
                        Price = economy.GetPrice(no),
                        Percent = economy.GetPercent(no),
                        BuyableCount = economy.GetBuyableCount(no),
                    });
                }
            }
            return goods;
        }

        // Builds the single-entry gold ItemDiff for the ItemDiffEvent/L2C response from the spent/
        // credited gold entry. `signedAmount` is the SIGNED delta (negative for a buy debit,
        // positive for a sell credit) — ItemStore.HandleItemDiff applies it as existing + delta,
        // matched by Id. An empty list when the entry is null (a caller-contract violation the
        // sufficiency gate already prevents).
        private List<Item> BuildGoldDiff(ItemModelEntry gold, long signedAmount)
        {
            var itemDiff = new List<Item>();
            if (gold != null)
            {
                itemDiff.Add(new Item
                {
                    Id = (ItemId)(ulong)gold.Id,
                    No = (ItemNo)gold.No,
                    Amount = (I64Id)signedAmount,
                    Lv = gold.Lv,
                    Opt = gold.Opt,
                });
            }
            return itemDiff;
        }

        // ── Pure cargo-slot helpers (the offline mirrors of genv.MergeCargo / decrementCargoSlot /
        // findCargoSlot). Operate on the parsed slot copy — no model state until ApplyCargo. ──

        // Merges `addAmount` units of `itemNo` (acquired at `unitPrice`) into the slot list — an
        // existing slot's amount grows and its AverageCost re-blends (CargoCostBlend), else a new
        // slot is appended. Mirror of genv.MergeCargo. Caller guarantees addAmount > 0.
        private static void MergeCargoSlot(
            List<CargoSlot> slots, int itemNo, long addAmount, int unitPrice)
        {
            foreach (CargoSlot s in slots)
            {
                if (s.ItemNo == itemNo)
                {
                    s.AverageCost = CargoCostBlend.Blend(s.Amount, s.AverageCost, addAmount, unitPrice);
                    s.Amount += addAmount;
                    return;
                }
            }
            slots.Add(new CargoSlot { ItemNo = itemNo, Amount = addAmount, AverageCost = unitPrice });
        }

        // Removes `amount` units of `itemNo` from its slot, dropping the slot when it reaches 0
        // (so an empty fleet marshals to NULL). AverageCost is PRESERVED on the remaining units (a
        // sale never reblends). Mirror of genv.DecrementCargo. Caller has validated sufficiency.
        private static void DecrementSlot(List<CargoSlot> slots, int itemNo, long amount)
        {
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].ItemNo == itemNo)
                {
                    slots[i].Amount -= amount;
                    if (slots[i].Amount <= 0)
                    {
                        slots.RemoveAt(i);
                    }
                    return;
                }
            }
        }

        // Returns the slot for itemNo, or null when the fleet holds none. Mirror of findCargoSlot.
        private static CargoSlot FindSlot(List<CargoSlot> slots, int itemNo)
        {
            foreach (CargoSlot s in slots)
            {
                if (s.ItemNo == itemNo)
                {
                    return s;
                }
            }
            return null;
        }

        // Typed reject helpers — thin wrappers over the shared LocalReject.Create, one per L2C
        // payload (NetworkResponse is generic on the payload). LocalReject resolves the code's
        // Handle and publishes the Proto on the bus so ServerErrorService toasts it, matching the
        // online HandleError path.
        private NetworkResponse<TradePortStatus> RejectPortStatus(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<TradePortStatus>(eventBus, code, onError);
        }

        private NetworkResponse<TradeBuy> RejectBuy(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<TradeBuy>(eventBus, code, onError);
        }

        private NetworkResponse<TradeSell> RejectSell(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<TradeSell>(eventBus, code, onError);
        }
    }
}
#endif
