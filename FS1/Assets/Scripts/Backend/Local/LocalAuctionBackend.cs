#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Backend.Local.World;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
using Newtonsoft.Json;
using UnityEngine;

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/route/auction/auction.go#handleStatus — change both sides
    // SERVER-PARITY: go/lobbyd/route/auction/register.go#handleRegister — change both sides
    // SERVER-PARITY: go/lobbyd/route/auction/buy.go#handleBuy — change both sides
    // SERVER-PARITY: go/lobbyd/route/auction/cancel.go#handleCancel — change both sides
    // SERVER-PARITY: go/lobbyd/route/auction/receive_proceeds.go#handleReceiveProceeds — change both sides
    // SERVER-PARITY: go/lobbyd/route/auction/reregister.go#handleReregister — change both sides
    // SERVER-PARITY: go/lobbyd/route/auction/query_products.go#handleQueryProducts — change both sides
    //
    // Auction (거래소) domain localbackend — the localbackend authority for the fixed-price
    // player marketplace (LOCALBACKEND.md §4 Layer 3 / go route/auction). Mutation-only: the
    // board is NOT part of the login status sweep (no ILocalStatusLoader) — StatusAsync lazy-
    // loads it on demand, mirroring the go auction/status, and the seller-side mutations gate
    // on that load via the model freshness stamp (the go "board not loaded → InvalidState").
    //
    // ★ Item delivery is MAIL-BORNE (both runtimes): buy/cancel never grant into the itemstore —
    //   they INSERT a delivery mail (MailNoAuctionBuy / MailNoAuctionCancel) in the SAME tx as
    //   the auction row move, and the acquisition semantics (storage gate / GetItem / Part D)
    //   run in the existing mail receive path. Post-commit the mail loader republishes
    //   MailStatus (the LocalCheatBackend cheat-mail pattern) so MailStore surfaces the mail.
    //
    // ★ SERVER-PARITY (INTENTIONAL DIVERGENCE): SELF-PURCHASE IS ALLOWED here. The go server
    //   rejects buying one's own listing (CodeAuctionCannotBuyOwn); the localbackend is a
    //   single-user build where EVERY listing is the save user's own — blocking self-purchase
    //   would make buy/receiveProceeds untestable, defeating the reason the auction exists in
    //   this build at all. Recorded in LOCALBACKEND_NO_COUNTERPART.md (의도적 분기).
    //
    // ★ SERVER-PARITY (INTENTIONAL DIVERGENCE): buy validates against the LOADED Secure* board
    //   model (StatusAsync first), where the go buy reads the row boardlessly from MySQL — the
    //   localbackend authority is the in-memory model (Layer 3), so a boardless read would
    //   bypass the cheat-defense layer. The auction UI always opens through Status, so the
    //   extra gate is invisible in practice.
    //
    // The mutations follow the LocalShipyardBackend envelope: mutationLock.WaitAsync →
    // freshness guard → validate against the Secure* models (mirror the go checks) → persist
    // one tx → post-commit apply models + BackupVerifiedAsync → publish → release. Reject
    // codes mirror go, one SPECIFIC reason per rejection; freshness / tx throw → InvalidState
    // (the localbackend-only guards).
    public sealed class LocalAuctionBackend : IAuctionBackend
    {
        // SERVER-PARITY (INTENTIONAL DIVERGENCE): true here, false on RemoteAuctionBackend —
        // the class-header self-purchase divergence exposed as the port capability the client
        // guard reads (IAuctionBackend.AllowsSelfBuy).
        public bool AllowsSelfBuy => true;

        // Test seam (EditMode runner): overrides the random activation cooldown so a fresh
        // listing is immediately buyable — the localbackend mirror of the go
        // SetActivationDelayFn. null = the CMS-driven random delay.
        internal static Func<long> ActivationDelayOverrideSec;

        private static readonly System.Random Rng = new();

        private readonly LocalBackend backend;
        private readonly ILocalAuctionDatabase db;
        private readonly NetworkEventBus eventBus;
        private readonly IGameClock clock;

        // The in-memory authoritative board (the genv.FAuctionBoard mirror) — every seller-side
        // mutation validates against THIS, never the Store.
        private readonly LocalAuctionModel model;

        // The localbackend `world/wauction` mirror (economy math + gate + extra codec).
        private readonly LocalAuctionWorld world;

        // The shared item-economy world/model — fee/price spends and the escrow validate/apply
        // run through these (the cross-domain item rule: no private item state).
        private readonly LocalItemWorld itemWorld;
        private readonly LocalItemModel itemModel;

        // The GetItem accumulation entry point (receiveProceeds credits Gold directly, the one
        // auction path that grants into the itemstore — buy/cancel deliver via mail, whose
        // receive path accumulates on its own).
        private readonly LocalTrackBackend trackBackend;

        // The mail loader — re-run post-commit after a buy/cancel inserts a delivery mail so
        // the mail model rebuilds and MailStatus republishes (the cheat-mail surface pattern).
        private readonly LocalMailBackend mailBackend;

        private readonly ICmsProvider cms;

        // Serializes every auction mutation on this instance (validate-before-first-await +
        // mutate-after-commit need a stable pre-mutation snapshot — the shipyard precedent).
        private readonly System.Threading.SemaphoreSlim mutationLock =
            new System.Threading.SemaphoreSlim(1, 1);

        public LocalAuctionBackend(
            LocalBackend backend, ILocalAuctionDatabase db, NetworkEventBus eventBus,
            IGameClock clock, LocalAuctionModel model, LocalAuctionWorld world,
            LocalItemWorld itemWorld, LocalItemModel itemModel,
            LocalTrackBackend trackBackend, LocalMailBackend mailBackend, ICmsProvider cms)
        {
            this.backend = backend;
            this.db = db;
            this.eventBus = eventBus;
            this.clock = clock;
            this.model = model;
            this.world = world;
            this.itemWorld = itemWorld;
            this.itemModel = itemModel;
            this.trackBackend = trackBackend;
            this.mailBackend = mailBackend;
            this.cms = cms;
        }

        // SERVER-PARITY: go/lobbyd/route/auction/auction.go#handleStatus — change both sides
        // Loads the board fresh from the DB on EVERY call (go parity: the go status reloads
        // because other users' buys flip rows; here the reload keeps the lazy-load contract
        // simple and idempotent) and stamps the model for the mutation freshness gate.
        public async UniTask<NetworkResponse<AuctionStatus>> StatusAsync(
            Action<AuctionStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!backend.ActiveSaveId.HasValue)
                {
                    return Reject<AuctionStatus>(EErrorCode.InvalidState, onError);
                }

                long now = clock.GetUnixSec();
                long cutoff = now - (long)AuctionHistoryLimitDay.Value * 86400L;

                AuctionBoardRows rows;
                try
                {
                    rows = await db.GetActiveSaveBoardRowsAsync(cutoff);
                }
                catch
                {
                    return Reject<AuctionStatus>(EErrorCode.AuctionLoadFailed, onError);
                }

                model.LoadFrom(rows.Active, rows.Sales, backend.ActiveSaveId);

                var result = new AuctionStatus { Products = model.ToStatusDtos() };
                eventBus.Publish<AuctionStatus>(result);
                onSuccess?.Invoke(result);
                return new NetworkResponse<AuctionStatus> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // SERVER-PARITY: go/lobbyd/route/auction/register.go#handleRegister — change both sides
        public async UniTask<NetworkResponse<AuctionRegister>> RegisterAsync(
            EAuctionCategory category, ItemNo productNo, ItemId itemId, long price, int count,
            Action<AuctionRegister> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness/board gate (go: board not loaded → InvalidState).
                if (!IsBoardFresh())
                {
                    return Reject<AuctionRegister>(EErrorCode.InvalidState, onError);
                }
                long userId = backend.ActiveSaveId.Value.Value;

                // (2) Resolve the product + shape checks (mirror the go register switch).
                CmsItemRow row;
                long escrowUniqueItemId = 0;
                string extra = null;
                if (category == EAuctionCategory.Item)
                {
                    row = cms.GetItem((int)productNo);
                    if (row == null || count < 1 || ItemTypeEx.IsUniqueType(row.ItemType))
                    {
                        return Reject<AuctionRegister>(EErrorCode.InvalidParam, onError);
                    }
                }
                else if (category == EAuctionCategory.Unique)
                {
                    if (count != 1)
                    {
                        return Reject<AuctionRegister>(EErrorCode.InvalidParam, onError);
                    }
                    ItemModelEntry instance = itemModel.FindById((long)(ulong)itemId);
                    if (instance == null)
                    {
                        return Reject<AuctionRegister>(EErrorCode.ItemNotFound, onError);
                    }
                    row = cms.GetItem(instance.No);
                    if (row == null || !ItemTypeEx.IsUniqueType(row.ItemType))
                    {
                        return Reject<AuctionRegister>(EErrorCode.InvalidParam, onError);
                    }
                    escrowUniqueItemId = instance.Id;
                    extra = world.MarshalExtra(instance.Lv, instance.Opt);
                    productNo = (ItemNo)instance.No;
                }
                else
                {
                    return Reject<AuctionRegister>(EErrorCode.InvalidParam, onError);
                }

                // (3) The listable-itemtype gate (v1: goods only).
                if (!world.IsListable(row))
                {
                    return Reject<AuctionRegister>(EErrorCode.AuctionCannotUse, onError);
                }

                // (4) Global price bounds on the listing TOTAL.
                if (!world.IsPriceInBounds(price))
                {
                    return Reject<AuctionRegister>(EErrorCode.AuctionNotRegisterablePrice, onError);
                }

                // (5) Concurrent-listings cap (expired-uncollected LISTED entries still count).
                if (model.CountListed() >= AuctionMaxListingsPerUser.Value)
                {
                    return Reject<AuctionRegister>(EErrorCode.AuctionCannotRegisterMore, onError);
                }

                // (6) Build + validate the spends against the Secure* item model: listing fee
                // (Gold; permil 0 = free) + the warehouse-ONLY stack escrow. The escrow door
                // never draws from fleet cargo (go ConsumeWarehouseFor).
                int goldNo = (int)ItemNoGold.Value;
                var spends = new Dictionary<int, long>();
                long fee = world.ListingFee(price);
                if (fee > 0)
                {
                    if (!itemWorld.CheckCost(goldNo, fee))
                    {
                        return Reject<AuctionRegister>(EErrorCode.InsufficientItem, onError);
                    }
                    spends[goldNo] = fee;
                }
                if (category == EAuctionCategory.Item)
                {
                    var escrow = new Dictionary<int, long> { { (int)productNo, count } };
                    if (!itemWorld.ConsumeWarehouseFor(escrow))
                    {
                        return Reject<AuctionRegister>(EErrorCode.InsufficientItem, onError);
                    }
                    spends.TryGetValue((int)productNo, out long running);
                    spends[(int)productNo] = running + count;
                }

                // The seller display name, denormalized into the listing (the go register
                // nicknames resolve; source = users.character_name, the LocalAuthBackend rule).
                string sellerName;
                try
                {
                    sellerName = await db.GetCharacterNameAsync(userId);
                }
                catch
                {
                    sellerName = null;
                }
                if (string.IsNullOrEmpty(sellerName))
                {
                    sellerName = "Player";
                }

                long now = clock.GetUnixSec();
                var rowToInsert = new AuctionRow
                {
                    ServerId = 1, // inert schema-parity column (single implicit world)
                    SellerUserId = userId,
                    SellerName = sellerName,
                    ProductCategory = (int)category,
                    ProductNo = (int)productNo,
                    Price = price,
                    Count = count,
                    Extra = extra,
                    CreateUnixSec = now + ActivationDelaySec(),
                    ExpirationUnixSec = now + AuctionListingDurationSec.Value,
                };

                // (7) Persist (the first persisting await): fee + escrow + the listing INSERT
                // in one tx. A throw leaves every model untouched (mutate-after-commit).
                long mintedId;
                try
                {
                    mintedId = await db.SaveRegisterAsync(
                        userId, spends, escrowUniqueItemId, rowToInsert);
                }
                catch
                {
                    return Reject<AuctionRegister>(EErrorCode.InvalidState, onError);
                }

                // (8) After commit: apply the stack spends to the items model + build the
                // negative diff; a unique escrow drops its instance (amount-0 post-state, the
                // cheat/delUnique shape). Bridge both to ItemStore ourselves (§6 GOTCHA).
                List<Item> itemDiff = itemWorld.ConsumeStackItemToDiff(spends);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                if (escrowUniqueItemId != 0)
                {
                    Item removed = itemWorld.ConsumeUniqueItemToDiff(escrowUniqueItemId);
                    if (removed != null)
                    {
                        eventBus.Publish(new ItemStatusEvent(new List<Item>(1) { removed }));
                        itemDiff.Add(removed);
                    }
                }

                var entry = new AuctionModelEntry
                {
                    Id = mintedId,
                    ServerId = rowToInsert.ServerId,
                    SellerUserId = userId,
                    SellerName = sellerName,
                    BuyerUserId = 0,
                    BidderUserId = 0,
                    State = (SecureInt)(int)EAuctionState.Listed,
                    ProductCategory = (int)category,
                    ProductNo = (SecureInt)(int)productNo,
                    Price = (SecureLong)price,
                    Count = (SecureInt)count,
                    Extra = extra,
                    CreateUnixSec = rowToInsert.CreateUnixSec,
                    ExpirationUnixSec = rowToInsert.ExpirationUnixSec,
                    TransactionUnixSec = 0,
                };
                model.ApplyRegister(entry);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var result = new AuctionRegister
                {
                    Product = model.ToWireDto(entry),
                    ItemDiff = itemDiff,
                };
                eventBus.Publish<AuctionRegister>(result);
                onSuccess?.Invoke(result);
                return new NetworkResponse<AuctionRegister> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // SERVER-PARITY: go/lobbyd/route/auction/query_products.go#handleQueryProducts — change both sides
        // The browse query — filter + ORDER BY directly on the SQLite auctions table (the
        // sanctioned no-Redis divergence; the world header records it). Paging/last_page
        // semantics mirror the go handler.
        public async UniTask<NetworkResponse<AuctionQueryProducts>> QueryProductsAsync(
            EAuctionCategory category, EAuctionSortPolicy sortPolicy, int page,
            IReadOnlyList<ItemNo> productNos = null,
            Action<AuctionQueryProducts> onSuccess = null,
            Action<Proto> onError = null)
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return Reject<AuctionQueryProducts>(EErrorCode.InvalidState, onError);
            }
            if ((category != EAuctionCategory.Item && category != EAuctionCategory.Unique) ||
                (sortPolicy != EAuctionSortPolicy.Recent &&
                 sortPolicy != EAuctionSortPolicy.PriceLow &&
                 sortPolicy != EAuctionSortPolicy.PriceHigh) ||
                page < 1 ||
                // Over-cap product_nos can only be a crafted request — the name search resolves
                // over the listable CMS rows and the cap is invariant-tested above their count
                // (the go handler's exact guard).
                (productNos != null && productNos.Count > LocalAuctionWorld.QueryProductNosMax))
            {
                return Reject<AuctionQueryProducts>(EErrorCode.InvalidParam, onError);
            }

            long userId = backend.ActiveSaveId.Value.Value;
            long now = clock.GetUnixSec();

            List<AuctionRow> rows;
            try
            {
                rows = await db.QueryActiveAsync(userId, (int)category, now, OrderByFor(sortPolicy));
            }
            catch
            {
                return Reject<AuctionQueryProducts>(EErrorCode.AuctionLoadFailed, onError);
            }

            // The name-search filter, applied BEFORE the page slice so paging + last_page
            // describe the FILTERED set (the go handler's pre-slice filter).
            if (productNos != null && productNos.Count > 0)
            {
                var wanted = new HashSet<int>();
                foreach (ItemNo no in productNos)
                {
                    wanted.Add((int)no);
                }
                rows.RemoveAll(r => !wanted.Contains(r.ProductNo));
            }

            int perPage = AuctionProductsPerPage.Value;
            int start = (page - 1) * perPage;
            int end = Math.Min(start + perPage, rows.Count);

            var products = new List<AuctionProduct>();
            for (int i = start; i < end; i++)
            {
                products.Add(RowToDto(rows[i]));
            }

            // last_page: 0 = full page (more may exist); page past the end = ceil(total/perPage);
            // a partial page = this page (the go handler's exact rule).
            int lastPage = 0;
            if (products.Count == 0)
            {
                lastPage = (rows.Count + perPage - 1) / perPage;
            }
            else if (products.Count < perPage)
            {
                lastPage = page;
            }

            var result = new AuctionQueryProducts
            {
                Products = products,
                LastPage = lastPage,
            };
            eventBus.Publish<AuctionQueryProducts>(result);
            onSuccess?.Invoke(result);
            return new NetworkResponse<AuctionQueryProducts> { IsSuccess = true, Data = result };
        }

        // SERVER-PARITY: go/lobbyd/route/auction/query_sale_prices.go#handleQuerySalePrices — change both sides
        // The 시세 read — aggregates the redis-table day buckets (direct SQL, no Secure* model:
        // display-only stats; see the LocalAuctionWorld 시세 section). Boardless like the go
        // route: it feeds the buy popup + sell panel, both reachable without a seller board.
        public async UniTask<NetworkResponse<AuctionQuerySalePrices>> QuerySalePricesAsync(
            EAuctionCategory category, ItemNo productNo,
            Action<AuctionQuerySalePrices> onSuccess = null,
            Action<Proto> onError = null)
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return Reject<AuctionQuerySalePrices>(EErrorCode.InvalidState, onError);
            }
            if ((category != EAuctionCategory.Item && category != EAuctionCategory.Unique) ||
                cms.GetItem((int)productNo) == null)
            {
                return Reject<AuctionQuerySalePrices>(EErrorCode.InvalidParam, onError);
            }

            long now = clock.GetUnixSec();
            long today = world.SalePriceDayOf(now);
            string prefix = world.SalePriceKeyPrefix(1, (int)category, (int)productNo);

            List<AuctionRedisKv> rows;
            try
            {
                rows = await db.GetRedisRowsByPrefixAsync(prefix);
            }
            catch
            {
                return Reject<AuctionQuerySalePrices>(EErrorCode.AuctionLoadFailed, onError);
            }

            var buckets = new Dictionary<long, SalePriceBucketJson>();
            foreach (AuctionRedisKv kv in rows)
            {
                if (!long.TryParse(kv.Key.Substring(prefix.Length), out long day))
                {
                    continue;
                }
                SalePriceBucketJson bucket = world.ParseSalePriceBucket(kv.Value);
                if (bucket != null)
                {
                    buckets[day] = bucket;
                }
            }

            SalePriceStats stats = world.BuildSalePriceStats(buckets, today);
            var dailyAvgs = new List<I64Id>(stats.DailyAvgs.Count);
            foreach (long avg in stats.DailyAvgs)
            {
                dailyAvgs.Add((I64Id)avg);
            }
            var result = new AuctionQuerySalePrices
            {
                DailyAvgs = dailyAvgs,
                Min = (I64Id)stats.Min,
                Avg = (I64Id)stats.Avg,
                Max = (I64Id)stats.Max,
                Count = stats.Count,
            };
            eventBus.Publish<AuctionQuerySalePrices>(result);
            onSuccess?.Invoke(result);
            return new NetworkResponse<AuctionQuerySalePrices> { IsSuccess = true, Data = result };
        }

        // SERVER-PARITY: go/lobbyd/route/auction/buy.go#handleBuy — change both sides
        // SELF-PURCHASE ALLOWED — see the class-header divergence note.
        public async UniTask<NetworkResponse<AuctionBuy>> BuyAsync(
            AuctionProductId id,
            Action<AuctionBuy> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!IsBoardFresh())
                {
                    return Reject<AuctionBuy>(EErrorCode.InvalidState, onError);
                }
                long userId = backend.ActiveSaveId.Value.Value;
                long listingId = (long)(ulong)id;

                AuctionModelEntry entry = model.FindById(listingId);
                if (entry == null)
                {
                    return Reject<AuctionBuy>(EErrorCode.AuctionNotFound, onError);
                }
                if ((int)entry.State != (int)EAuctionState.Listed)
                {
                    return Reject<AuctionBuy>(EErrorCode.AuctionAlreadySold, onError);
                }

                long now = clock.GetUnixSec();
                if (entry.CreateUnixSec > now)
                {
                    return Reject<AuctionBuy>(EErrorCode.AuctionNotBuyableYet, onError);
                }
                if (entry.ExpirationUnixSec < now)
                {
                    return Reject<AuctionBuy>(EErrorCode.AuctionExpired, onError);
                }

                // The price deduct is the ONLY item change (the product rides the mail),
                // validated against the Secure* gold amount.
                int goldNo = (int)ItemNoGold.Value;
                long price = (long)entry.Price;
                if (!itemWorld.CheckCost(goldNo, price))
                {
                    return Reject<AuctionBuy>(EErrorCode.InsufficientItem, onError);
                }
                var spends = new Dictionary<int, long> { { goldNo, price } };

                // The delivery mail (unique state included via lv/opt).
                List<AttachmentJson> attachment = world.AttachmentFromEntry(entry);
                if (attachment == null)
                {
                    return Reject<AuctionBuy>(EErrorCode.Unavailable, onError);
                }
                int mailCms = (int)MailNoAuctionBuy.Value;
                long mailExpire = MailExpireFor(mailCms, now);

                var sale = new AuctionSaleRow
                {
                    Id = entry.Id,
                    ServerId = entry.ServerId,
                    SellerUserId = entry.SellerUserId,
                    BuyerUserId = userId,
                    State = (int)EAuctionState.Sold,
                    ProductCategory = entry.ProductCategory,
                    ProductNo = (int)entry.ProductNo,
                    Price = price,
                    Count = (int)entry.Count,
                    Extra = entry.Extra,
                    CreateUnixSec = entry.CreateUnixSec,
                    ExpirationUnixSec = entry.ExpirationUnixSec,
                    TransactionUnixSec = now,
                };

                // 시세 day-bucket fold + lazy prune, computed pre-tx under the mutation lock
                // (single-writer, so the read-fold-write cannot race). The upsert rides the buy
                // tx (go records post-commit into Redis — the tx here is strictly stronger).
                long today = world.SalePriceDayOf(now);
                string bucketKey = world.SalePriceKey(
                    sale.ServerId, sale.ProductCategory, sale.ProductNo, today);
                string bucketJson;
                var staleBucketKeys = new List<string>();
                try
                {
                    string existing = await db.GetRedisValueAsync(bucketKey);
                    bucketJson = world.FoldSalePriceBucketJson(
                        existing, world.SalePriceUnit(price, (int)entry.Count));

                    // Prune this product's buckets past the retention window (the go EXPIRE
                    // (window+2)-days analog).
                    string prefix = world.SalePriceKeyPrefix(
                        sale.ServerId, sale.ProductCategory, sale.ProductNo);
                    long cutoffDay = today - (LocalAuctionWorld.SalePricesChartMaxDisplayDays + 2);
                    foreach (AuctionRedisKv kv in await db.GetRedisRowsByPrefixAsync(prefix))
                    {
                        if (long.TryParse(kv.Key.Substring(prefix.Length), out long day) &&
                            day < cutoffDay)
                        {
                            staleBucketKeys.Add(kv.Key);
                        }
                    }
                }
                catch
                {
                    return Reject<AuctionBuy>(EErrorCode.InvalidState, onError);
                }

                long mailId;
                try
                {
                    mailId = await db.SaveBuyAsync(
                        userId, spends,
                        mailCms, JsonConvert.SerializeObject(attachment), now, mailExpire,
                        entry.Id, sale,
                        bucketKey, bucketJson, staleBucketKeys);
                }
                catch
                {
                    return Reject<AuctionBuy>(EErrorCode.InvalidState, onError);
                }

                // After commit: gold spend (delta bridge), board flip, mail surface, publish.
                List<Item> itemDiff = itemWorld.ConsumeStackItemToDiff(spends);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                model.ApplyBuy(entry.Id, userId, now);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                // Surface the delivery mail to MailStore: re-run the mail loader (rebuilds the
                // mail model from the mails table + republishes MailStatus — the cheat pattern).
                // Guarded: the buy is already durable (tx committed, models mirrored, backup
                // refreshed), so a failure here must NOT strand the success response — the mail
                // row surfaces on the next mail/status regardless.
                try
                {
                    await mailBackend.LoadAndPublishAsync();
                }
                catch (Exception e)
                {
                    Debug.LogWarning(
                        $"[LocalAuctionBackend] post-buy mail republish failed (mail arrives on " +
                        $"the next mail/status): {e.Message}");
                }

                var result = new AuctionBuy
                {
                    Product = model.ToWireDto(entry),
                    ItemDiff = itemDiff,
                    Mail = BuildMailDto(mailId, mailCms, now, mailExpire, attachment),
                };
                eventBus.Publish<AuctionBuy>(result);
                onSuccess?.Invoke(result);
                return new NetworkResponse<AuctionBuy> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // SERVER-PARITY: go/lobbyd/route/auction/cancel.go#handleCancel — change both sides
        public async UniTask<NetworkResponse<AuctionCancel>> CancelAsync(
            AuctionProductId id,
            Action<AuctionCancel> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!IsBoardFresh())
                {
                    return Reject<AuctionCancel>(EErrorCode.InvalidState, onError);
                }
                long userId = backend.ActiveSaveId.Value.Value;
                long listingId = (long)(ulong)id;

                AuctionModelEntry entry = model.FindById(listingId);
                if (entry == null)
                {
                    return Reject<AuctionCancel>(EErrorCode.AuctionNotFound, onError);
                }
                if ((int)entry.State != (int)EAuctionState.Listed)
                {
                    return Reject<AuctionCancel>(EErrorCode.AuctionAlreadySold, onError);
                }

                // The escrow-return mail (a full warehouse never blocks a cancel — the mail
                // holds the product; the listing fee is NOT refunded).
                List<AttachmentJson> attachment = world.AttachmentFromEntry(entry);
                if (attachment == null)
                {
                    return Reject<AuctionCancel>(EErrorCode.Unavailable, onError);
                }
                long now = clock.GetUnixSec();
                int mailCms = (int)MailNoAuctionCancel.Value;
                long mailExpire = MailExpireFor(mailCms, now);

                long mailId;
                try
                {
                    mailId = await db.SaveCancelAsync(
                        userId, mailCms, JsonConvert.SerializeObject(attachment), now, mailExpire,
                        entry.Id);
                }
                catch
                {
                    return Reject<AuctionCancel>(EErrorCode.InvalidState, onError);
                }

                model.ApplyCancel(entry.Id);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);
                // Guarded like the buy path: the cancel is already durable — a mail-republish
                // failure must not strand the success response.
                try
                {
                    await mailBackend.LoadAndPublishAsync();
                }
                catch (Exception e)
                {
                    Debug.LogWarning(
                        $"[LocalAuctionBackend] post-cancel mail republish failed (mail arrives " +
                        $"on the next mail/status): {e.Message}");
                }

                var result = new AuctionCancel
                {
                    Id = id,
                    Mail = BuildMailDto(mailId, mailCms, now, mailExpire, attachment),
                };
                eventBus.Publish<AuctionCancel>(result);
                onSuccess?.Invoke(result);
                return new NetworkResponse<AuctionCancel> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // SERVER-PARITY: go/lobbyd/route/auction/receive_proceeds.go#handleReceiveProceeds — change both sides
        public async UniTask<NetworkResponse<AuctionReceiveProceeds>> ReceiveProceedsAsync(
            List<AuctionProductId> ids,
            Action<AuctionReceiveProceeds> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (ids == null || ids.Count == 0)
                {
                    return Reject<AuctionReceiveProceeds>(EErrorCode.InvalidParam, onError);
                }
                if (!IsBoardFresh())
                {
                    return Reject<AuctionReceiveProceeds>(EErrorCode.InvalidState, onError);
                }
                long userId = backend.ActiveSaveId.Value.Value;

                // Dedupe (a duplicated id would fail its second conditional UPDATE and roll the
                // whole collection back) + validate every sale against the Secure* board.
                var dedupedIds = new List<long>();
                var seen = new HashSet<long>();
                long proceeds = 0;
                foreach (AuctionProductId wrapped in ids)
                {
                    long listingId = (long)(ulong)wrapped;
                    if (!seen.Add(listingId))
                    {
                        continue;
                    }
                    // The go settlement validates against the auction_sales ARCHIVE (not the
                    // board): a still-LISTED id has no archive row → NotFound; NotSold is
                    // reserved for an archived-but-already-DONE row (the re-collect case).
                    // The model mirrors both tables, so state==Listed maps to the no-archive-row
                    // outcome here.
                    AuctionModelEntry entry = model.FindById(listingId);
                    if (entry == null || (int)entry.State == (int)EAuctionState.Listed)
                    {
                        return Reject<AuctionReceiveProceeds>(EErrorCode.AuctionNotFound, onError);
                    }
                    if ((int)entry.State != (int)EAuctionState.Sold)
                    {
                        return Reject<AuctionReceiveProceeds>(EErrorCode.AuctionNotSold, onError);
                    }
                    dedupedIds.Add(listingId);
                    long price = (long)entry.Price;
                    proceeds += price - world.SaleCommission(price);
                }

                int goldNo = (int)ItemNoGold.Value;
                var grants = new Dictionary<int, long>();
                if (proceeds > 0)
                {
                    grants[goldNo] = proceeds;
                }

                // Cap gate BEFORE the persist (the go ValidateOptionalDiff mirror): the grant
                // router drops an over-cap grant WHOLE while the SOLD→DONE flips would still
                // commit — value loss. Gold (Money) is uncapped today, so this is defensive
                // parity for any future cappable proceeds currency.
                if (proceeds > 0 && !itemWorld.CheckCanInc(goldNo, proceeds))
                {
                    return Reject<AuctionReceiveProceeds>(EErrorCode.ItemLimitExceeded, onError);
                }

                // GetItem 적립 (the go receiveProceeds gold accumulation mirror) — same-tx.
                TrackUpsertData trackUpsert = trackBackend.PrepareGetItemAccumulation(
                    grants, out TrackAccumulationResult trackResult);

                List<ItemRow> granted;
                try
                {
                    granted = await db.SaveReceiveProceedsAsync(
                        userId, grants, cms, trackUpsert, dedupedIds);
                }
                catch
                {
                    return Reject<AuctionReceiveProceeds>(EErrorCode.InvalidState, onError);
                }

                // After commit: mirror the gold grant into the items model, flip the sales done,
                // accumulate track, backup, publish. The ItemStore bridge + the response carry
                // the SIGNED POSITIVE DELTA (BuildGrantedItemDiff → ItemDiffEvent — the go
                // ItemDiffToProtoItems / mail-receive shape): the reward popup and any "you
                // received X" consumer must see the amount EARNED, not the post-state total.
                itemWorld.ApplyGrantedRows(granted);
                List<Item> itemDiff = itemWorld.BuildGrantedItemDiff(granted, grants);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                model.ApplyReceiveProceeds(dedupedIds);
                trackBackend.ApplyAndPublish(trackResult);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var wireIds = new List<AuctionProductId>(dedupedIds.Count);
                foreach (long listingId in dedupedIds)
                {
                    wireIds.Add((AuctionProductId)(ulong)listingId);
                }
                var result = new AuctionReceiveProceeds
                {
                    Ids = wireIds,
                    ItemDiff = itemDiff,
                };
                eventBus.Publish<AuctionReceiveProceeds>(result);
                onSuccess?.Invoke(result);
                return new NetworkResponse<AuctionReceiveProceeds> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // SERVER-PARITY: go/lobbyd/route/auction/reregister.go#handleReregister — change both sides
        public async UniTask<NetworkResponse<AuctionReregister>> ReregisterAsync(
            AuctionProductId id, long price,
            Action<AuctionReregister> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!IsBoardFresh())
                {
                    return Reject<AuctionReregister>(EErrorCode.InvalidState, onError);
                }
                long userId = backend.ActiveSaveId.Value.Value;
                long listingId = (long)(ulong)id;

                AuctionModelEntry entry = model.FindById(listingId);
                if (entry == null)
                {
                    return Reject<AuctionReregister>(EErrorCode.AuctionNotFound, onError);
                }
                if ((int)entry.State != (int)EAuctionState.Listed)
                {
                    return Reject<AuctionReregister>(EErrorCode.AuctionAlreadySold, onError);
                }

                long now = clock.GetUnixSec();
                if (entry.ExpirationUnixSec > now)
                {
                    return Reject<AuctionReregister>(EErrorCode.AuctionNotExpired, onError);
                }
                if (!world.IsPriceInBounds(price))
                {
                    return Reject<AuctionReregister>(EErrorCode.AuctionNotRegisterablePrice, onError);
                }

                // The listing fee is charged AGAIN (permil 0 = free, empty spends).
                int goldNo = (int)ItemNoGold.Value;
                var spends = new Dictionary<int, long>();
                long fee = world.ListingFee(price);
                if (fee > 0)
                {
                    if (!itemWorld.CheckCost(goldNo, fee))
                    {
                        return Reject<AuctionReregister>(EErrorCode.InsufficientItem, onError);
                    }
                    spends[goldNo] = fee;
                }

                long newCreate = now + ActivationDelaySec();
                long newExpiration = now + AuctionListingDurationSec.Value;

                try
                {
                    await db.SaveReregisterAsync(
                        userId, spends, entry.Id, price, newCreate, newExpiration);
                }
                catch
                {
                    return Reject<AuctionReregister>(EErrorCode.InvalidState, onError);
                }

                List<Item> itemDiff = itemWorld.ConsumeStackItemToDiff(spends);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                model.ApplyReregister(entry.Id, price, newCreate, newExpiration);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var result = new AuctionReregister
                {
                    Product = model.ToWireDto(entry),
                    ItemDiff = itemDiff,
                };
                eventBus.Publish<AuctionReregister>(result);
                onSuccess?.Invoke(result);
                return new NetworkResponse<AuctionReregister> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // The board freshness gate (LOCALBACKEND.md G1 + the go "status first" board gate).
        private bool IsBoardFresh()
        {
            return backend.ActiveSaveId.HasValue &&
                model.LoadedForSaveId != null &&
                model.LoadedForSaveId == backend.ActiveSaveId;
        }

        // The random activation cooldown (rand[AuctionActivationCooltimeSecMin, Max] — the go
        // defaultActivationDelay mirror; max < min collapses to min), or the test override.
        private static long ActivationDelaySec()
        {
            Func<long> over = ActivationDelayOverrideSec;
            if (over != null)
            {
                return over();
            }
            int min = AuctionActivationCooltimeSecMin.Value;
            int max = AuctionActivationCooltimeSecMax.Value;
            if (max < min)
            {
                max = min;
            }
            return Rng.Next(min, max + 1);
        }

        // Mail expiry from the CMS RetensionSec (0 = no expiry) — the wmail.CreateMail rule.
        private long MailExpireFor(int mailCmsId, long nowSec)
        {
            CmsMailRow mailRow = cms.GetMail(mailCmsId);
            if (mailRow != null && mailRow.RetensionSec > 0)
            {
                return nowSec + mailRow.RetensionSec;
            }
            return 0;
        }

        // Builds the response Mail DTO for the freshly-inserted delivery mail. Title/body ride
        // empty — the row stores NULL and every reader (MailStore via the republished
        // MailStatus, the go client alike) falls back to the CMS template text.
        private static Mail BuildMailDto(
            long mailId, int mailCmsId, long createdSec, long expireSec,
            List<AttachmentJson> attachment)
        {
            var attached = new List<StackDropItem>(attachment.Count);
            foreach (AttachmentJson a in attachment)
            {
                attached.Add(new StackDropItem
                {
                    No = (ItemNo)a.No,
                    Amount = (I64Id)a.Amount,
                    Lv = a.Lv,
                    Opt = a.Opt ?? string.Empty,
                });
            }
            return new Mail
            {
                MailId = (MailId)(ulong)mailId,
                CmsId = (MailNo)mailCmsId,
                State = EMailState.Unread,
                CreatedUnixSec = createdSec,
                ExpireUnixSec = expireSec,
                AttachedItems = attached,
            };
        }

        // The fixed ORDER BY clause per sort policy (never user input — see QueryActiveAsync).
        // recent = newest activation first; price = UNIT price (price/count, the go
        // unitPriceScore mirror) ascending/descending.
        private static string OrderByFor(EAuctionSortPolicy policy)
        {
            switch (policy)
            {
                case EAuctionSortPolicy.PriceLow:
                    return "(CAST(price AS REAL) / count) ASC, id ASC";
                case EAuctionSortPolicy.PriceHigh:
                    return "(CAST(price AS REAL) / count) DESC, id DESC";
                default:
                    return "create_unix_sec DESC, id DESC";
            }
        }

        // Builds the browse DTO straight from a queried active row (row existence == listed).
        private static AuctionProduct RowToDto(AuctionRow row)
        {
            return new AuctionProduct
            {
                Id = (AuctionProductId)(ulong)row.Id,
                State = EAuctionState.Listed,
                SellerUserId = (UserId)(uint)row.SellerUserId,
                SellerName = row.SellerName ?? string.Empty,
                BuyerUserId = (UserId)0u,
                ProductCategory = (EAuctionCategory)row.ProductCategory,
                ProductNo = (ItemNo)row.ProductNo,
                Price = (I64Id)row.Price,
                Count = row.Count,
                Extra = row.Extra ?? string.Empty,
                CreateTimeUnixSec = (I64Id)row.CreateUnixSec,
                ExpirationTimeUnixSec = (I64Id)row.ExpirationUnixSec,
                TransactionTimeUnixSec = (I64Id)0L,
            };
        }

        private NetworkResponse<T> Reject<T>(EErrorCode code, Action<Proto> onError) where T : class
        {
            return LocalReject.Create<T>(eventBus, code, onError);
        }
    }
}
#endif
