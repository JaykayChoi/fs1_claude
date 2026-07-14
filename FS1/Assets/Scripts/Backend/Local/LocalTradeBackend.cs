#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Backend.Dto;
using FS1.Backend.Local.World;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/route/trade/buy.go#handleBuy — change both sides
    // SERVER-PARITY: go/lobbyd/route/trade/sell.go#handleSell — change both sides
    // SERVER-PARITY: go/lobbyd/route/trade/port_status.go#handlePortStatus — change both sides
    // Trade (교역소) domain localbackend — the localbackend authority for buying/selling goods
    // between the itemstore gold currency and the FirstFleet's cargo hold. It implements
    // ITradeBackend (GetPortStatus / Buy / Sell) and is the localbackend twin of the go handlers
    // route/trade/{port_status,buy,sell}.go.
    //
    // PURE COMPOSITION — no own price table, no own Secure* economy model, no ILocalStatusLoader of its
    // own. Trade owns no persisted ECONOMY state: it validates against and mutates the SHARED
    // LocalItemModel (the gold stack) + LocalFleetModel (the FirstFleet's cargo), the same DI singletons
    // the Item/Fleet loaders populate — exactly like LocalCargoBackend (never a Store). The one piece of
    // trade-OWNED persisted state is the per-(port, user) buyableCount tally (LocalTradeBoughtModel,
    // filled by its own LocalTradeBoughtLoader, Order 10), which this backend WRITES after each buy
    // commit. The freshness guard reads the LoadedForSaveId of EVERY model a trade depends on: the shared
    // LocalItemModel + LocalFleetModel it mutates AND the LocalTradePricePercentModel + LocalTradeTaxModel
    // the economy seam prices against AND the LocalTradeBoughtModel the buy gate + AddBought touch (the
    // trade loaders run LAST in the login sweep, so the 시세/tax/bought models can lag item/fleet on a save
    // switch). There is no facilityModel here — trade never touches storage (the bought goods ride cargo,
    // not the warehouse).
    //
    // ECONOMY VIA AN INJECTED SEAM — all buy/sell-price/percent/buyableCount reads go through
    // ILocalBackendTradeEconomy (LocalBackendTradeEconomy, the byte-identical mirror of go
    // genv.TradeWorldStore's per-(port, goods) ceil/floor math). The 시세 percent it reads comes from the
    // in-memory Secure* LocalTradePricePercentModel (loaded at game-load) — the SERVER-PARITY storage
    // divergence (go reads Redis; the localbackend reads the model). See STEAM_BUILD_MODE.md § Trade 시세.
    //
    // The flow mirrors the go handlers and the LocalCargoBackend pattern exactly: validate every
    // gate against the in-memory models BEFORE the first await (the tx), persist in ONE tx (the
    // trade DB's composite gold+fleets write), then AFTER commit (main thread via the resumed
    // SyncContext) mutate the models, refresh the backup, and publish the L2C event AND — because
    // localbackend publishing bypasses NetworkClientBase.DispatchResponseEffects (the LOCALBACKEND.md
    // GOTCHA) — the matching ItemDiffEvent so ItemStore updates (a buy's negative gold delta, a
    // sell's positive gold delta). NO ItemStatusEvent (LocalCargoBackend publishes only
    // ItemDiffEvent — match it). NO TrackDiff: the server trade accumulates none (a cargo
    // buy/sell credits/debits the hold, not the inventory GetItem hook — buy.go/sell.go build a
    // no-op trackDiff for response symmetry only), so localbackend emits none either (server parity).
    //
    // Reject codes mirror the go handlers, SPECIFIC reason per gate (handle:toast — the player is
    // told why, the game never closes): count <= 0 / unknown port-or-goods / goods-not-in-market
    // → InvalidParam; moving (not docked) fleet → PortTooFar; price drift → TradePriceChanged;
    // cargo overflow → FleetCargoFull; gold short → InsufficientItem (buy); cargo slot missing or
    // short → TradeNoCargo (sell). InvalidState is reserved for the localbackend-only guards with no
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

        // The economy seam — all buy/sell-price/percent/buyableCount reads (the byte-identical mirror
        // of go genv.TradeWorldStore's per-(port, goods) math, reading the in-memory Secure* 시세 model).
        private readonly ILocalBackendTradeEconomy economy;

        // The 시세 wall-clock catch-up — advances the mean reversion over the real time elapsed since the
        // last advance. Run LAZILY at the start of every port_status/buy/sell (inside the lock, before
        // any price read) so a fetch/trade after a long absence prices against the recovered 시세, not
        // the stale stored value — the localbackend analog of the go server's realmd hourly cron having
        // run while the player was away. Idempotent + freshness-guarded inside the engine (a fresh save
        // just anchors the stamp; a not-yet-due/stale model is a no-op). SERVER-PARITY (INTENTIONAL
        // DIVERGENCE): go advances via cron; the localbackend via this wall-clock catch-up.
        private readonly LocalTradePricePercentCatchup catchup;

        // The SHARED in-memory 시세 / tax / commerce authorities the economy seam prices against (the
        // SAME DI singletons LocalBackendTradeEconomy reads + the trade loaders, Order 6/7/8, populate).
        // NOT read for prices here — the seam does that — but their LoadedForSaveId stamps are part of
        // the freshness guard: a save switch where item/fleet reloaded but the trade loaders had not yet
        // repopulated 시세/tax/commerce would otherwise price a buy/sell (and its buyableCount stock,
        // which reads the commerce level) against the PREVIOUS save's values.
        private readonly LocalTradePricePercentModel pricePercentModel;
        private readonly LocalTradeTaxModel taxModel;

        // The 시세 persistence — write-through for the trade-impact (phase 4) percent move. After each
        // buy/sell commit the economy seam flips the in-memory 시세 model (ApplyImpact); this persists
        // the moved port's whole goods->percent blob, BEST-EFFORT (a failure only lets the on-disk 시세
        // lag the in-memory authority until the next 시세 write / catch-up). Same write-through the
        // mean-reversion catch-up uses (SavePortPercentsAsync).
        private readonly ILocalTradePricePercentDatabase pricePercentDb;

        // The commerce level authority the economy's buyableCount STOCK reads
        // (LocalBackendTradeEconomy.GetBuyableCount → commerceModel.GetLevel). Held ONLY for its
        // LoadedForSaveId in the freshness guard — like 시세/tax. (Without it the guard relied on the
        // transitive loader-Order guarantee commerce[8] < bought[10]; checking it explicitly removes
        // that fragility, matching how 시세/tax are guarded.)
        private readonly LocalTownCommerceModel commerceModel;

        // The SHARED in-memory 교역 이벤트(phase 5) authority — the economy seam reads it in ApplyImpact (the
        // 품귀/과잉 비시장-매도 보정) and ComputePortGoods surfaces each goods' EventType on the wire. Held for its
        // LoadedForSaveId in the freshness guard (a save switch where item/fleet reloaded but the event
        // loader, Order 8, had not yet repopulated would otherwise read the PREVIOUS save's events) AND
        // read directly for the per-goods EventType. NEVER the Store.
        private readonly LocalTradeEventModel eventModel;

        // The SHARED in-memory per-(port, user) bought authority (the SAME DI singleton the bought
        // loader, Order 10, populates) — the buyableCount allowance the economy seam reads (STOCK −
        // bought) AND this backend writes after every buy commit. Its LoadedForSaveId is part of the
        // freshness guard (the buy gate + post-commit AddBought must run against THIS save's tally).
        private readonly LocalTradeBoughtModel boughtModel;

        // The bought persistence — the write-through redis-table store for the per-(port, user) bought
        // state. Written best-effort AFTER each buy commit (SnapshotPort → SavePortBoughtAsync), never on
        // the read path (the bought model loads at game-load via the bought loader). A persist failure
        // only lets the user buy slightly past the cap until the window resets.
        private readonly ILocalTradeBoughtDatabase boughtDb;

        // The localbackend witem mirror (the shared item-economy math/model-op layer). Trade's ONLY
        // itemstore op is the GOLD stack: the buy affordability gate + debit and the sell credit
        // route through it (CheckCost / ConsumeStackItemToDiff / AddStackItemToDiff) so the gold
        // arithmetic shares the one copy every consumer uses. The goods themselves never touch the
        // itemstore — they ride the FirstFleet cargo (fleetModel), which stays unchanged.
        private readonly LocalItemWorld itemWorld;

        // Serializes the WHOLE of each mutation (validate → tx → mutate → publish) on this
        // instance, exactly like LocalCargoBackend.mutationLock. Both the gold stack and the cargo
        // are validated BEFORE the first await and mutated AFTER commit, so without this lock two
        // overlapping calls (a rapid double-click while the first awaits its tx) could both validate
        // the same pre-state and both commit. ONE lock for all methods because they share the same
        // item + fleet models.
        private readonly System.Threading.SemaphoreSlim mutationLock =
            new System.Threading.SemaphoreSlim(1, 1);

        public LocalTradeBackend(
            LocalBackend backend, ILocalTradeDatabase db, NetworkEventBus eventBus,
            ICmsProvider cms, LocalItemModel itemModel, LocalFleetModel fleetModel,
            ILocalBackendTradeEconomy economy, LocalItemWorld itemWorld,
            LocalTradePricePercentModel pricePercentModel, LocalTradeTaxModel taxModel,
            ILocalTradePricePercentDatabase pricePercentDb, LocalTradePricePercentCatchup catchup,
            LocalTradeBoughtModel boughtModel, ILocalTradeBoughtDatabase boughtDb,
            LocalTownCommerceModel commerceModel, LocalTradeEventModel eventModel)
        {
            this.backend = backend;
            this.db = db;
            this.eventBus = eventBus;
            this.cms = cms;
            this.itemModel = itemModel;
            this.fleetModel = fleetModel;
            this.economy = economy;
            this.itemWorld = itemWorld;
            this.pricePercentModel = pricePercentModel;
            this.taxModel = taxModel;
            this.pricePercentDb = pricePercentDb;
            this.catchup = catchup;
            this.boughtModel = boughtModel;
            this.boughtDb = boughtDb;
            this.commerceModel = commerceModel;
            this.eventModel = eventModel;
        }

        // SERVER-PARITY: go/lobbyd/route/trade/port_status.go#handlePortStatus — change both sides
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
                // Lazily advance the 시세 mean reversion over wall-clock elapsed before pricing this fetch (the
                // localbackend analog of the realmd cron having run while away). No-op when not due /
                // a fresh save / a stale model — see LocalTradePricePercentCatchup.
                await catchup.RunCatchupAsync();

                // Freshness guard (LOCALBACKEND.md G1), same gate BuyAsync/SellAsync apply: port_status
                // prices every goods through the economy seam against the 시세 (pricePercentModel) + 총독 tax
                // (taxModel) models. The trade loaders (Order 6/7) run LAST in the login sweep, so on a
                // save switch those models can lag item/fleet by a beat — without this check a
                // GetPortStatusAsync reached in that window would price against the PREVIOUS save's
                // percent/tax. Localbackend-only: the go server reads Redis per request and has no
                // staleness concept, so this guard has no go counterpart. InvalidState (no go analogue).
                if (!ModelsFresh())
                {
                    return RejectPortStatus(EErrorCode.InvalidState, onError);
                }

                CmsPortRow port = cms.GetPort(portNo);
                if (port == null)
                {
                    return RejectPortStatus(EErrorCode.InvalidParam, onError);
                }

                // Sample the restock-window clock ONCE for this fetch so every goods' BuyableCount reads
                // against the same now (wall-clock — localbackend single-player has no server clock).
                long nowSec = LocalTradeBoughtModel.NowSec();
                var result = new TradePortStatus
                {
                    PortNo = portNo,
                    Goods = ComputePortGoods(port, nowSec),
                    TaxPermille = economy.GetTaxPermille(portNo),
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

        // SERVER-PARITY: go/lobbyd/route/trade/buy.go#handleBuy — change both sides
        // SERVER-PARITY (INTENTIONAL DIVERGENCE): the dock gate drops go handleBuy's
        // RoughPortDistance(fleet, port) <= FLEET_PORT_ENTER_MAX_TILES (<=4.0) clause and uses the
        // strict client FleetDockStatus.IsDockedAtPort (squared tile dist) instead — an accepted
        // single-player relaxation within the cheat ceiling.
        // trade/buy — purchase `count` of `goodsNo` for `totalPrice` (the TAX-INCLUDED total for the
        // whole quantity, NOT a per-unit price), debiting that total from the itemstore gold and
        // crediting the goods to the FirstFleet cargo. Faithful mirror of go handleBuy. Gates IN ORDER
        // (each its own reject code, no state mutated until all pass).
        public async UniTask<NetworkResponse<TradeBuy>> BuyAsync(
            PortNo portNo, GoodsNo goodsNo, int totalPrice, int count,
            Action<TradeBuy> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // Lazily advance the 시세 mean reversion over wall-clock elapsed before this buy prices/charges
                // (the localbackend analog of the realmd cron). No-op when not due / a fresh save / a
                // stale model — see LocalTradePricePercentCatchup.
                await catchup.RunCatchupAsync();

                // Sample the restock-window clock ONCE here and reuse it for BOTH the buyableCount gate
                // (7) AND the post-commit AddBought below, so the gate and the record agree on the
                // window (wall-clock — localbackend single-player has no server clock). Mirror of go
                // buy.go reading nowFn().Unix() once at gate 3.3.
                long nowSec = LocalTradeBoughtModel.NowSec();

                // (1) param — count <= 0 → InvalidParam (go buy gate 1).
                if (count <= 0)
                {
                    return RejectBuy(EErrorCode.InvalidParam, onError);
                }

                // (2) Freshness guard (LOCALBACKEND.md G1) on BOTH shared models — a buy
                // validates/mutates the gold stack AND the fleet cargo. The localbackend-only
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

                // (4) fleet — the SINGLE active fleet is the localbackend FirstFleet (go
                // wfleet.FirstFleet). nil = unseeded fleet store → InvalidState (go buy gate 4).
                if (!fleetModel.TryGetFirstEntry(out FleetModelEntry fleet))
                {
                    return RejectBuy(EErrorCode.InvalidState, onError);
                }

                // (5) docked — the FirstFleet must be DOCKED at THIS port: stationary AND within the
                // port's dock radius. Mirrors go IsFleetDockedAtPort (!isMoving AND
                // RoughPortDistance(fleet, port) <= FLEET_PORT_ENTER_MAX_TILES) via the SAME client
                // FleetDockStatus.IsDockedAtPort the online ArrivePort path uses
                // (LocalFleetModel.IsFirstEntryDockedAtPort, against the CMS port marker pos), so a
                // fleet can no longer buy at a port it is not adjacent to. Not-docked → PortTooFar.
                if (!fleetModel.IsFirstEntryDockedAtPort(port.PosX, port.PosY))
                {
                    return RejectBuy(EErrorCode.PortTooFar, onError);
                }

                // (6) market — the goods must be tradable AND actually sold at THIS port. Buy is
                // port-restricted: membership is the goods' ItemNo being in this port's Market, read
                // from CmsEx.MarketByPortItem (the CmsEx ex-map, mirroring go buy gate 6's
                // cms.MarketByPortItem[port.No][goods.ItemNo] check). Absent ⇒ InvalidParam — not
                // reachable from legit UI (which only lists in-market goods), so a tampered request
                // lands here.
                if (!goods.IsTradable
                    || !CmsEx.MarketByPortItem.TryGetValue(port.No, out var byItem)
                    || !byItem.ContainsKey(goods.ItemNo))
                {
                    return RejectBuy(EErrorCode.InvalidParam, onError);
                }

                // (7) buyableCount — the port's per-user restock-window remaining must cover count (구매
                // 가능 수량 / 재입고, phase 3 — go buy gate 7 / 3.3). GetBuyableCount returns the remaining
                // (STOCK − units already bought this window), floored at 0; base 0 ⇒ stock 0 (SOLD OUT).
                // An active phase-5 교역 이벤트 (품귀/과잉) also scales the stock ceiling here — GetBuyableCount
                // reads eventModel.GetEvent and applies ApplyEventBuyableMod, so a 품귀 can shrink this
                // remaining (and gate a buy) while active. Uses the SAME nowSec sampled above, reused by the
                // post-commit AddBought so the gate and the record agree on the window. Over-count →
                // TradeNotEnoughStock (handle:toast — the player is told the port is out, the game runs on).
                if (count > economy.GetBuyableCount(portNo, goodsNo, nowSec))
                {
                    return RejectBuy(EErrorCode.TradeNotEnoughStock, onError);
                }

                // (8) price — the economy's TAX-INCLUDED TOTAL for `count` is authoritative; a drifted
                // client total rejects (go buy gate 8 → CodeTradePriceChanged). The SAME serverTotal is
                // charged below AS-IS (count is INSIDE the pre-tax rounding + tax applied once on the
                // total — see GetBuyTotal), so the charged price can never disagree with the validated
                // total, and it is NEVER × count again.
                //
                // US-07 single-read: read the 시세 percent ONCE here and thread that SAME value through
                // both the total gate AND the AverageCost basis below (GetBuyTotalWithPercent /
                // GetBuyPriceWithPercent) — mirror of go buy.go. Reading it twice would let a writer that
                // moves the percent between the two reads (the lazy catch-up runs once above, but phase-4
                // immediate-reaction adds a mid-request writer) make the charged total and the recorded
                // cargo cost disagree.
                int percent = economy.GetPercent(portNo, goodsNo);
                int serverTotal = economy.GetBuyTotalWithPercent(portNo, goodsNo, count, percent);
                if (totalPrice != serverTotal)
                {
                    return RejectBuy(EErrorCode.TradePriceChanged, onError);
                }

                // (9) capacity — total cargo (sum of amounts) must not exceed the fleet's computed
                // cargo capacity = Σ member-ship CargoCapacity (0 for an empty fleet) after this buy
                // → FleetCargoFull (go buy gate 9). Derived per-fleet from CMS, mirroring the go
                // server's Σ CargoCapacity (no hardcoded 100).
                List<CargoSlot> slots = fleetModel.ParseCargoSlots(fleet);
                long cargoTotal = 0;
                foreach (CargoSlot s in slots)
                {
                    cargoTotal += s.Amount;
                }
                long fleetCargoMax = fleetModel.FleetCargoCapacity(fleet.FleetIdx, cms);
                if (cargoTotal + count > fleetCargoMax)
                {
                    return RejectBuy(EErrorCode.FleetCargoFull, onError);
                }

                // (10) gold — the itemstore gold stack must cover serverTotal (the tax-included total,
                // NOT × count) → else InsufficientItem (go buy gate 10). Validated against the Secure*
                // items model.
                int goldItemNo = (int)ItemNoGold.Value;
                long goldCost = serverTotal;
                if (!itemWorld.CheckCost(goldItemNo, goldCost))
                {
                    return RejectBuy(EErrorCode.InsufficientItem, onError);
                }

                // Build the post-purchase cargo off a COPY (no model mutation until the tx commits).
                // The destination slot's AverageCost is a PER-UNIT cost basis, so it blends from the
                // PRE-TAX UNIT buy price (NOT serverTotal, a quantity total incl. tax) — go MergeCargo
                // / CargoCostBlend over unitBuyPrice (genv.BuyPriceWithPercent). Uses the SAME percent
                // read at gate 8 (US-07) so the cost basis matches the charged total exactly.
                int unitBuyPrice = economy.GetBuyPriceWithPercent(portNo, goodsNo, percent);
                LocalFleetModel.MergeCargoSlot(slots, goods.ItemNo, count, unitBuyPrice);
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
                // the itemstore (the witem mirror spends the stack amount only — gold average_cost
                // left at 0, R5), apply the new cargo manifest to the fleet, refresh the
                // write-driven backup once per committed tx, then publish.
                //
                // The gold consume delta (NEGATIVE amount) — the localbackend ItemDiffEvent bridge
                // (DispatchResponseEffects does not run in localbackend; spends → negative deltas matched
                // by Id). ConsumeStackItemToDiff SpendStacks the single gold entry and returns the
                // one negative-delta Item (Id/No/-goldCost/Lv/Opt), used exactly where the gold diff
                // was used.
                List<Item> itemDiff =
                    itemWorld.ConsumeStackItemToDiff(new Dictionary<int, long> { { goldItemNo, goldCost } });
                fleetModel.ApplyCargo(fleet, slots);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                // Record the purchase against the per-user restock-window allowance (phase-3
                // buyableCount). AFTER the commit + BEST-EFFORT, mirroring go's post-commit AddBought: a
                // persist failure here only lets the user buy slightly past the cap until the window
                // resets — never a gold/cargo inconsistency (that is the tx above). Uses the SAME nowSec
                // as gate 7 so the restock window is consistent within the request. (A 0-base SOLD-OUT
                // goods never reaches here — gate 7 already rejected it.) The model mutation is in-memory
                // + sync (always applied); only the DB write-through is wrapped + swallowed.
                boughtModel.AddBought(port.No, goods.ItemNo, count, nowSec);
                try
                {
                    TradeBoughtRow snapshot = boughtModel.SnapshotPort(port.No);
                    await boughtDb.SavePortBoughtAsync(port.No, snapshot.Reset, snapshot.Items);
                }
                catch
                {
                    // Best-effort persist — swallow. The in-memory tally already advanced, so the buy
                    // gate stays correct this session; only the on-disk record lags until the next buy.
                }

                // Move the (port, goods) 시세 UP by this purchase's volume (거래량 즉시 반영, phase 4) — mirror
                // of go genv.TradeWorldStore.ApplyImpact in buy.go, post-commit + best-effort. side +1 = buy
                // raises the 시세. Reuses the SAME `percent` read at gate 8 for the edge-damp room. Runs
                // BEFORE the ComputePortGoods below so the response carries the moved 시세.
                await ApplyImpactAndPersistAsync(portNo, goodsNo, count, +1, percent);

                // Wire-shape Fleet DTO (go ToProtoFleet parity), NOT the internal calculator-feed
                // ToDto. A trade only ever runs on a DOCKED (stationary) fleet, so ToWireDto takes
                // the stationary short-circuit and never touches the tilemap — null is safe.
                Fleet fleetDto = fleetModel.ToWireDto(fleet, null, cms);
                var result = new TradeBuy
                {
                    PortNo = portNo,
                    Fleet = fleetDto,
                    ItemDiff = itemDiff,
                    Goods = ComputePortGoods(port, nowSec),
                    TaxPermille = economy.GetTaxPermille(portNo),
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

        // SERVER-PARITY: go/lobbyd/route/trade/sell.go#handleSell — change both sides
        // SERVER-PARITY (INTENTIONAL DIVERGENCE): the dock gate drops go handleSell's
        // RoughPortDistance(fleet, port) > FLEET_PORT_ENTER_MAX_TILES (>4.0) clause and uses the
        // strict client FleetDockStatus.IsDockedAtPort (squared tile dist) instead — an accepted
        // single-player relaxation within the cheat ceiling.
        // trade/sell — sell `count` of `goodsNo` from the FirstFleet cargo for `totalPrice` (the
        // TAX-INCLUDED total for the whole quantity, NOT a per-unit price), the inverse of buy: cargo →
        // gold CREDIT. Faithful mirror of go handleSell.
        public async UniTask<NetworkResponse<TradeSell>> SellAsync(
            PortNo portNo, GoodsNo goodsNo, int totalPrice, int count,
            Action<TradeSell> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // Lazily advance the 시세 mean reversion over wall-clock elapsed before this sell prices/credits
                // (the localbackend analog of the realmd cron). No-op when not due / a fresh save / a
                // stale model — see LocalTradePricePercentCatchup.
                await catchup.RunCatchupAsync();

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

                // (5) docked — the FirstFleet must be DOCKED at THIS port (stationary AND within the
                // dock radius), mirroring go's sell dock gate. Same FleetDockStatus.IsDockedAtPort as
                // BuyAsync gate 5 (against the CMS port marker pos). Not-docked → PortTooFar.
                if (!fleetModel.IsFirstEntryDockedAtPort(port.PosX, port.PosY))
                {
                    return RejectSell(EErrorCode.PortTooFar, onError);
                }

                // (6) market — tradable only; selling is deliberately NOT port-restricted (go sell
                // gate 6): a fleet may sell ANY tradable cargo at ANY docked port, regardless of
                // whether this port's market buys it. Buy stays port-restricted (BuyAsync gate 6
                // keeps the cms.Market membership check) — you can only purchase what a port
                // stocks. `port` is still resolved above for the docked gate.
                if (!goods.IsTradable)
                {
                    return RejectSell(EErrorCode.InvalidParam, onError);
                }

                // (7) cargo — the fleet must hold `count` of this goods' backing item. Cargo holds
                // at most one slot per ItemNo (MergeCargo dedups), so this is a single-slot lookup.
                // Absent or short → CodeTradeNoCargo (go sell gate 7, a recoverable mis-tap toast).
                List<CargoSlot> slots = fleetModel.ParseCargoSlots(fleet);
                CargoSlot slot = LocalFleetModel.FindSlot(slots, goods.ItemNo);
                if (slot == null || slot.Amount < count)
                {
                    return RejectSell(EErrorCode.TradeNoCargo, onError);
                }

                // (8) price — the economy's TAX-INCLUDED TOTAL for `count` is authoritative; a drifted
                // client total rejects (go sell gate 8 → CodeTradePriceChanged). The SAME serverTotal is
                // credited below AS-IS (count INSIDE the pre-tax floor, buyback when home, customs tax
                // applied once on the total — see GetSellTotal), so the credited price can never
                // disagree with the validated total, and it is NEVER × count again.
                int serverTotal = economy.GetSellTotal(portNo, goodsNo, count);
                if (totalPrice != serverTotal)
                {
                    return RejectSell(EErrorCode.TradePriceChanged, onError);
                }

                // Build the post-sale cargo off a COPY (no model mutation until the tx commits).
                // DecrementSlot preserves AverageCost on the remaining units (a sale never reblends
                // cost basis) and drops a slot reduced to exactly 0 — genv.DecrementCargo parity.
                LocalFleetModel.DecrementSlot(slots, goods.ItemNo, count);
                string newCargoJson = LocalFleetModel.MarshalCargoSlots(slots);

                long userId = backend.ActiveSaveId.Value.Value;
                int goldItemNo = (int)ItemNoGold.Value;
                long goldCredit = serverTotal;

                // (8.5) gold stack present — go sell.go:135-139 rejects when the user holds NO gold
                // item row (goldStack == nil). The sell credit is an items UPDATE (amount += credit),
                // so a missing gold row would silently credit nothing while the cargo decrement still
                // commits — a loss of the sale proceeds. Reject before the tx (mirror go). Unreachable
                // in normal play (a seller always holds a gold stack), but go-faithful + closes the
                // silent-loss footgun. HasCurrency(itemNo) is true iff a gold row exists (any amount
                // >= 0) — the existence probe routed through the world so no backend touches
                // LocalItemModel directly (RunCargoFallbackGuardTests).
                if (!itemWorld.HasCurrency(goldItemNo))
                {
                    return RejectSell(EErrorCode.InvalidState, onError);
                }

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
                // AddStackItemToDiff credits the gold stack via SpendStack(goldItemNo, -goldCredit) —
                // a pure amount += that mutates amount only and leaves average_cost untouched (gold
                // stays cost 0, R5; a positive grant via ApplyGrantWithCost would stamp an absolute
                // average_cost and corrupt the gold row) — and returns the single POSITIVE signed
                // Item (Id/No/+goldCredit/Lv/Opt). null when the stack is absent (the gate prevents
                // it). The gold credit delta feeds the localbackend ItemDiffEvent bridge.
                Item goldCreditItem = itemWorld.AddStackItemToDiff(goldItemNo, goldCredit);
                fleetModel.ApplyCargo(fleet, slots);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var itemDiff = new List<Item>();
                if (goldCreditItem != null)
                {
                    itemDiff.Add(goldCreditItem);
                }

                // Move the (port, goods) 시세 DOWN by this sale's volume (거래량 즉시 반영, phase 4) — mirror of
                // go genv.TradeWorldStore.ApplyImpact in sell.go, post-commit + best-effort. side -1 = sell
                // lowers the 시세. Sell keeps no `percent` local (no AverageCost reblend), so read the
                // current percent fresh for the edge-damp room. Runs BEFORE ComputePortGoods below so the
                // response carries the moved 시세.
                int sellPercent = economy.GetPercent(portNo, goodsNo);
                await ApplyImpactAndPersistAsync(portNo, goodsNo, count, -1, sellPercent);

                // Wire-shape Fleet DTO (stationary short-circuit — see BuyAsync).
                Fleet fleetDto = fleetModel.ToWireDto(fleet, null, cms);
                // Sell does NOT gate on stock, but the response's port_goods still carries each goods'
                // BuyableCount (remaining at THIS port), so sample the window clock once for it.
                long nowSec = LocalTradeBoughtModel.NowSec();
                var result = new TradeSell
                {
                    PortNo = portNo,
                    Fleet = fleetDto,
                    ItemDiff = itemDiff,
                    Goods = ComputePortGoods(port, nowSec),
                    TaxPermille = economy.GetTaxPermille(portNo),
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

        // ALL shared models a trade reads/mutates must have been loaded for the currently active save —
        // the localbackend freshness guard (LOCALBACKEND.md G1). A trade validates/mutates the gold
        // stack (itemModel) AND the fleet cargo (fleetModel), and prices every buy/sell against the
        // 시세 (pricePercentModel) + 총독 tax (taxModel) + commerce level (commerceModel — the buyableCount
        // STOCK input) + the per-user bought tally (boughtModel) through the economy seam. The trade
        // loaders (Order 6/7/8/10) run LAST in the login sweep, so on a save switch these models can lag
        // item/fleet by a beat — without these checks a buy/sell could price (or stock-gate) against the
        // PREVIOUS save's values. SaveId's == lifts to nullable, so null (never-loaded) and mismatch (stale) both fail. No
        // facility model — trade never touches storage.
        private bool ModelsFresh()
        {
            SaveId? active = backend.ActiveSaveId;
            return itemModel.LoadedForSaveId != null
                && itemModel.LoadedForSaveId == active
                && fleetModel.LoadedForSaveId != null
                && fleetModel.LoadedForSaveId == active
                && pricePercentModel.LoadedForSaveId != null
                && pricePercentModel.LoadedForSaveId == active
                && taxModel.LoadedForSaveId != null
                && taxModel.LoadedForSaveId == active
                && commerceModel.LoadedForSaveId != null
                && commerceModel.LoadedForSaveId == active
                && boughtModel.LoadedForSaveId != null
                && boughtModel.LoadedForSaveId == active
                && eventModel.LoadedForSaveId != null
                && eventModel.LoadedForSaveId == active;
        }

        // SERVER-PARITY: go/lobbyd/route/trade/port_status.go#computePortGoods — change both sides
        // Builds the port's 시세 list — the localbackend mirror of go computePortGoods, the single walk
        // shared by GetPortStatus / Buy / Sell so all three return an IDENTICAL goods set for the
        // same (port, cargo) (the client keys port_goods off the response).
        //
        // The list is the UNION (deduped by goods_no) of two sources:
        //   (a) the port's MARKET goods (buyable here) — 1:N fan-out: for each of the port's Market
        //       rows (CmsEx.MarketByPortItem — the CmsEx ex-map, no raw scan, mirroring go
        //       cms.MarketByPortItem) we walk marketRow.ItemNoRow.GoodsNoRows and emit ONE PortGoods
        //       per TRADABLE goods (NOT one per Market row) — a market item with multiple tradable
        //       goods produces multiple entries.
        //   (b) the player's first-fleet CARGO goods (sellable here even if not in the market) — each
        //       cargo slot is keyed by ItemNo (item→goods is 1:N), so we fan out the item's tradable
        //       goods, deduped against (a). This is what lets the client price a SELL of a goods NOT
        //       in this port's market (selling is not port-restricted, SellAsync gate 6): the client
        //       gets the goods' real 시세 from the response instead of assuming the default — so there
        //       is NO percent=100 assumption for a held-but-not-stocked goods. The cargo source is the
        //       SAME LocalFleetModel FirstFleet the sell path validates against.
        //
        // RAW INPUTS ONLY (locked design — trade-price-transport-redesign.md): the response no longer
        // carries computed prices. Each PortGoods emits only the 시세 Percent (the per-(port, goods) raw
        // input the client computes the buy/sell price from) + the per-user BuyableCount (구매 가능 수량 /
        // 재입고, phase 3 — STOCK − bought this restock window, floored at 0; base 0 ⇒ stock 0 / SOLD
        // OUT; 0 also for a cargo-only sell goods not stocked here). The per-port 총독 tax rides the
        // enclosing response's TaxPermille, NOT per goods. A port with no tradable goods and an empty
        // cargo yields an empty list. `nowSec` is the restock-window clock sampled once by the caller so
        // every goods' BuyableCount reads against the same now.
        private List<PortGoods> ComputePortGoods(CmsPortRow port, long nowSec)
        {
            var goods = new List<PortGoods>();
            var portNo = new PortNo(port.No);
            var seen = new HashSet<int>();

            // Load this port's active 교역 이벤트(phase 5) ONCE and surface each goods' event type on the wire
            // so the client can show a per-goods indicator (mirror of go computePortGoods' one GetPortEvents
            // read). The client does NOT recompute price from it — the moved Percent already reflects the
            // event band; EventType is display-only. Absent ⇒ None(0).
            IReadOnlyDictionary<int, ETradeEventType> events = eventModel.GetPortEvents(port.No);

            void Add(CmsGoodsRow goodsRow)
            {
                if (goodsRow == null || !goodsRow.IsTradable || !seen.Add(goodsRow.No))
                {
                    return;
                }
                GoodsNo no = goodsRow.GetCmsType();
                goods.Add(new PortGoods
                {
                    GoodsNo = no,
                    Percent = economy.GetPercent(portNo, no),
                    BuyableCount = economy.GetBuyableCount(portNo, no, nowSec),
                    EventType = events.TryGetValue(goodsRow.No, out ETradeEventType evt) ? evt : ETradeEventType.None,
                });
            }

            // (a) the port's MARKET goods.
            if (CmsEx.MarketByPortItem.TryGetValue(port.No, out var byItem))
            {
                foreach (CmsMarketRow marketRow in byItem.Values)
                {
                    if (marketRow == null || marketRow.ItemNoRow == null)
                    {
                        continue;
                    }
                    foreach (CmsGoodsRow goodsRow in marketRow.ItemNoRow.GoodsNoRows)
                    {
                        Add(goodsRow);
                    }
                }
            }

            // (b) the player's first-fleet CARGO goods, deduped against (a) via `seen`. nil-safe — an
            // unseeded fleet just yields the market goods.
            if (fleetModel.TryGetFirstEntry(out FleetModelEntry fleet))
            {
                foreach (CargoSlot slot in fleetModel.ParseCargoSlots(fleet))
                {
                    CmsItemRow itemRow = cms.GetItem(slot.ItemNo);
                    if (itemRow?.GoodsNoRows == null)
                    {
                        continue;
                    }
                    foreach (CmsGoodsRow goodsRow in itemRow.GoodsNoRows)
                    {
                        Add(goodsRow);
                    }
                }
            }
            return goods;
        }

        // Applies the trade-impact 시세 move (거래량 즉시 반영, phase 4) and write-through persists it —
        // the shared post-commit path for BuyAsync (side +1) and SellAsync (side -1). economy.ApplyImpact
        // flips the in-memory Secure* 시세 model (compute delta → accumulate → clamp to band); when it
        // moved, the port's whole goods->percent blob is persisted BEST-EFFORT (a failure only lets the
        // on-disk 시세 lag the in-memory authority until the next 시세 write / catch-up — never a
        // gold/cargo inconsistency, that committed in the tx). Mirrors the go handlers' post-commit
        // best-effort ApplyImpact + the AddBought persist pattern.
        private async UniTask ApplyImpactAndPersistAsync(PortNo portNo, GoodsNo goodsNo, int count, int side, int percentAtGate)
        {
            if (!economy.ApplyImpact(portNo, goodsNo, count, side, percentAtGate))
            {
                return; // no move (no room / zero magnitude / invalid band) — nothing to persist.
            }
            try
            {
                await pricePercentDb.SavePortPercentsAsync(portNo.Value, pricePercentModel.SnapshotPort(portNo.Value));
            }
            catch
            {
                // Best-effort persist — swallow. The in-memory 시세 already advanced (the model is the
                // session authority); only the on-disk record lags until the next 시세 write / catch-up.
            }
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
