#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using SQLite;

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/wdb/auction.go#LocalAuctionDatabase — change both sides
    // DB-query + DB-write layer for the localbackend auction tables (the "DB queries" half of the
    // domain's two-class split; LocalAuctionBackend is the API/business half). The ONLY place
    // that knows the auctions/auction_sales SQL + row shapes.
    //
    // The hot/cold split mirrors the go wdb: `auctions` holds ACTIVE listings only (row
    // existence == listed; a buy MOVES the row to `auction_sales` inside the buy tx), and every
    // Save* runs the value writes FIRST with the auction statements last (the go guard-last
    // batch order: items → mails → auctions → auction_sales; the track upsert is written LAST
    // per the localbackend convention — LocalCargoDatabase precedent). The conditional
    // one-row guards (DELETE/UPDATE affected != 1 → throw) roll the whole tx back, exactly like
    // the go ModifySingle batch failure — single-player has no real races, but the guards keep
    // a stale-model bug from half-committing value.
    public interface ILocalAuctionDatabase
    {
        // The active save's WHOLE board: every active listing + every sale that is still
        // settlement-relevant (state sold, or done with transaction_unix_sec >= historyCutoff —
        // the AuctionHistoryLimitDay window). Load entry for LocalAuctionModel.LoadFrom.
        UniTask<AuctionBoardRows> GetActiveSaveBoardRowsAsync(long historyCutoffUnixSec);

        // The browse query — the sanctioned no-Redis divergence: filter (category + activated +
        // unexpired) AND order directly in SQL. orderBy is one of the fixed clauses
        // LocalAuctionBackend.OrderByFor builds (never user input).
        UniTask<List<AuctionRow>> QueryActiveAsync(
            long userId, int category, long nowUnixSec, string orderBy);

        // Register persist (go wdb.SaveAuctionRegister mirror): deduct the listing fee +
        // stack escrow via itemDb.DeductStack / delete the unique escrow row, then INSERT the
        // active listing — ONE atomic tx. Mints the listing id (MAX+1 across BOTH tables — ids
        // stay unique through the auctions→auction_sales move) and returns it.
        UniTask<long> SaveRegisterAsync(
            long userId, IReadOnlyDictionary<int, long> spends, long escrowUniqueItemId,
            AuctionRow row);

        // Buy persist (go wdb.SaveAuctionBuy mirror): deduct the price gold → INSERT the
        // delivery mail (the mail rides the SAME tx — a failed guard rolls it back) → the
        // conditional DELETE of the active row (the guard) → INSERT the archive sale row →
        // the 시세 day-bucket upsert + lazy prune (the go side records the bucket best-effort
        // POST-commit into Redis; here the redis TABLE rides the same tx — strictly stronger,
        // and the pre-folded JSON/stale keys are computed by the backend before the tx under
        // the mutation lock). Returns the minted mail_id.
        UniTask<long> SaveBuyAsync(
            long userId, IReadOnlyDictionary<int, long> spends,
            int mailCmsId, string attachmentJson, long mailCreatedUnixSec, long mailExpireUnixSec,
            long activeId, AuctionSaleRow sale,
            string salePriceKey, string salePriceBucketJson,
            IReadOnlyList<string> staleSalePriceKeys);

        // Cancel persist (go wdb.SaveAuctionCancel mirror): INSERT the escrow-return mail →
        // the conditional DELETE of the active row. No archive trace. Returns the minted mail_id.
        UniTask<long> SaveCancelAsync(
            long userId, int mailCmsId, string attachmentJson,
            long mailCreatedUnixSec, long mailExpireUnixSec, long id);

        // ReceiveProceeds persist (go wdb.SaveAuctionReceiveProceeds mirror): grant the proceeds
        // Gold through the shared router → one conditional SOLD→DONE UPDATE per sale (the
        // double-collect guards) → the GetItem track upsert LAST. Returns the granted rows'
        // post-state for the model mirror + ItemStatusEvent.
        UniTask<List<ItemRow>> SaveReceiveProceedsAsync(
            long userId, IReadOnlyDictionary<int, long> grants, ICmsProvider cms,
            TrackUpsertData trackUpsert, IReadOnlyList<long> ids);

        // Reregister persist (go wdb.SaveAuctionReregister mirror): deduct the listing fee →
        // the conditional price/clock refresh on the active row (the guard).
        UniTask SaveReregisterAsync(
            long userId, IReadOnlyDictionary<int, long> spends,
            long id, long price, long createUnixSec, long expirationUnixSec);

        // The seller display name source: users.character_name (the LocalAuthBackend nickname
        // rule — null/empty falls back to "Player" at the caller). Read at register time only.
        UniTask<string> GetCharacterNameAsync(long userId);

        // One redis-table value by exact key (null when absent) — the 시세 bucket read the buy
        // path folds before its tx. Direct redis-table SQL by design (no Secure* model — see the
        // LocalAuctionWorld 시세 section).
        UniTask<string> GetRedisValueAsync(string key);

        // Every redis-table row under a key prefix — one product's 시세 bucket family for the
        // querySalePrices aggregation and the lazy prune scan.
        UniTask<List<AuctionRedisKv>> GetRedisRowsByPrefixAsync(string prefix);
    }

    public sealed class LocalAuctionDatabase : ILocalAuctionDatabase
    {
        private readonly LocalBackend backend;

        // The items DB, injected so the fee/price deducts and the proceeds grant ride the
        // auction tx (the DB→DB edge — DeductStack/GrantAttachments run on THIS conn, the
        // LocalShipyardDatabase.SaveBuildShipAsync pattern).
        private readonly ILocalItemDatabase itemDb;

        public LocalAuctionDatabase(LocalBackend backend, ILocalItemDatabase itemDb)
        {
            this.backend = backend;
            this.itemDb = itemDb;
        }

        public async UniTask<AuctionBoardRows> GetActiveSaveBoardRowsAsync(long historyCutoffUnixSec)
        {
            var result = new AuctionBoardRows();
            if (!backend.ActiveSaveId.HasValue)
            {
                return result;
            }
            long userId = backend.ActiveSaveId.Value.Value;

            result.Active = await backend.Db.QueryAsync<AuctionRow>(
                "SELECT user_id, id, server_id, seller_user_id, seller_name, bidder_user_id, " +
                "product_category, product_no, price, count, extra, create_unix_sec, " +
                "expiration_unix_sec " +
                "FROM auctions WHERE user_id = ?",
                userId);

            result.Sales = await backend.Db.QueryAsync<AuctionSaleRow>(
                "SELECT user_id, id, server_id, seller_user_id, buyer_user_id, state, " +
                "product_category, product_no, price, count, extra, create_unix_sec, " +
                "expiration_unix_sec, transaction_unix_sec " +
                "FROM auction_sales WHERE user_id = ? AND (state = 1 OR (state = 2 AND transaction_unix_sec >= ?))",
                userId, historyCutoffUnixSec);

            return result;
        }

        public async UniTask<List<AuctionRow>> QueryActiveAsync(
            long userId, int category, long nowUnixSec, string orderBy)
        {
            // Activation + lazy-expiry filtering in the WHERE (the go queryProducts.lua
            // semantics: hidden before create_unix_sec, gone past expiration_unix_sec); the
            // ORDER BY clause is one of the fixed OrderByFor strings (never user input).
            return await backend.Db.QueryAsync<AuctionRow>(
                "SELECT user_id, id, server_id, seller_user_id, seller_name, bidder_user_id, " +
                "product_category, product_no, price, count, extra, create_unix_sec, " +
                "expiration_unix_sec " +
                "FROM auctions WHERE user_id = ? AND product_category = ? " +
                "AND create_unix_sec <= ? AND expiration_unix_sec >= ? " +
                "ORDER BY " + orderBy,
                userId, category, nowUnixSec, nowUnixSec);
        }

        public async UniTask<long> SaveRegisterAsync(
            long userId, IReadOnlyDictionary<int, long> spends, long escrowUniqueItemId,
            AuctionRow row)
        {
            long mintedId = 0;
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // Value writes first (items), the auction INSERT last (the go batch order).
                if (spends != null)
                {
                    foreach (KeyValuePair<int, long> kv in spends)
                    {
                        itemDb.DeductStack(conn, userId, kv.Key, kv.Value);
                    }
                }
                if (escrowUniqueItemId != 0)
                {
                    LocalItemDatabase.DeleteUniqueForEscrow(conn, userId, escrowUniqueItemId);
                }

                // Listing ids stay unique across the auctions→auction_sales move, so the minter
                // spans BOTH tables (the go side uses node-scoped sqflake; MAX+1 is the
                // localbackend convention).
                mintedId = conn.ExecuteScalar<long>(
                    "SELECT IFNULL(MAX(id), 0) + 1 FROM (" +
                    "SELECT id FROM auctions WHERE user_id = ? " +
                    "UNION ALL SELECT id FROM auction_sales WHERE user_id = ?)",
                    userId, userId);

                conn.Execute(
                    "INSERT INTO auctions " +
                    "(user_id, id, server_id, seller_user_id, seller_name, bidder_user_id, " +
                    "product_category, product_no, price, count, extra, create_unix_sec, " +
                    "expiration_unix_sec) " +
                    "VALUES (?, ?, ?, ?, ?, 0, ?, ?, ?, ?, ?, ?, ?)",
                    userId, mintedId, row.ServerId, row.SellerUserId, row.SellerName ?? string.Empty,
                    row.ProductCategory, row.ProductNo, row.Price, row.Count, row.Extra,
                    row.CreateUnixSec, row.ExpirationUnixSec);
            });
            return mintedId;
        }

        public async UniTask<long> SaveBuyAsync(
            long userId, IReadOnlyDictionary<int, long> spends,
            int mailCmsId, string attachmentJson, long mailCreatedUnixSec, long mailExpireUnixSec,
            long activeId, AuctionSaleRow sale,
            string salePriceKey, string salePriceBucketJson,
            IReadOnlyList<string> staleSalePriceKeys)
        {
            long mailId = 0;
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // items → mails → auctions DELETE (guard) → auction_sales INSERT (go order).
                if (spends != null)
                {
                    foreach (KeyValuePair<int, long> kv in spends)
                    {
                        itemDb.DeductStack(conn, userId, kv.Key, kv.Value);
                    }
                }

                mailId = LocalMailDatabase.InsertMailForDelivery(
                    conn, userId, mailCmsId, attachmentJson, mailCreatedUnixSec, mailExpireUnixSec);

                // bidder_user_id = 0: the reserved claim-lock guard, inert single-player but
                // kept for row-shape/guard parity with the go DELETE.
                int affected = conn.Execute(
                    "DELETE FROM auctions WHERE user_id = ? AND id = ? AND bidder_user_id = 0",
                    userId, activeId);
                if (affected != 1)
                {
                    throw new System.InvalidOperationException(
                        $"auction buy guard matched {affected} rows for id {activeId}");
                }

                conn.Execute(
                    "INSERT INTO auction_sales " +
                    "(user_id, id, server_id, seller_user_id, buyer_user_id, state, " +
                    "product_category, product_no, price, count, extra, create_unix_sec, " +
                    "expiration_unix_sec, transaction_unix_sec) " +
                    "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)",
                    userId, sale.Id, sale.ServerId, sale.SellerUserId, sale.BuyerUserId,
                    sale.State, sale.ProductCategory, sale.ProductNo, sale.Price, sale.Count,
                    sale.Extra, sale.CreateUnixSec, sale.ExpirationUnixSec,
                    sale.TransactionUnixSec);

                // 시세 day-bucket upsert + lazy prune (buckets past the retention window).
                if (!string.IsNullOrEmpty(salePriceKey))
                {
                    conn.Execute(
                        "INSERT OR REPLACE INTO redis (key, value) VALUES (?, ?)",
                        salePriceKey, salePriceBucketJson);
                }
                if (staleSalePriceKeys != null)
                {
                    foreach (string stale in staleSalePriceKeys)
                    {
                        conn.Execute("DELETE FROM redis WHERE key = ?", stale);
                    }
                }
            });
            return mailId;
        }

        public async UniTask<long> SaveCancelAsync(
            long userId, int mailCmsId, string attachmentJson,
            long mailCreatedUnixSec, long mailExpireUnixSec, long id)
        {
            long mailId = 0;
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // mails → auctions DELETE (guard); a cancel leaves NO archive trace.
                mailId = LocalMailDatabase.InsertMailForDelivery(
                    conn, userId, mailCmsId, attachmentJson, mailCreatedUnixSec, mailExpireUnixSec);

                int affected = conn.Execute(
                    "DELETE FROM auctions WHERE user_id = ? AND id = ? AND bidder_user_id = 0",
                    userId, id);
                if (affected != 1)
                {
                    throw new System.InvalidOperationException(
                        $"auction cancel guard matched {affected} rows for id {id}");
                }
            });
            return mailId;
        }

        public async UniTask<List<ItemRow>> SaveReceiveProceedsAsync(
            long userId, IReadOnlyDictionary<int, long> grants, ICmsProvider cms,
            TrackUpsertData trackUpsert, IReadOnlyList<long> ids)
        {
            List<ItemRow> granted = null;
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // items grant → auction_sales UPDATEs (guards) → track upsert LAST (the
                // localbackend same-tx GetItem rule; LocalCargoDatabase precedent).
                granted = itemDb.GrantAttachments(conn, userId, grants, cms);

                foreach (long id in ids)
                {
                    int affected = conn.Execute(
                        "UPDATE auction_sales SET state = 2 WHERE user_id = ? AND id = ? AND state = 1",
                        userId, id);
                    if (affected != 1)
                    {
                        throw new System.InvalidOperationException(
                            $"auction receiveProceeds guard matched {affected} rows for id {id}");
                    }
                }

                LocalTrackDatabase.UpsertInTransaction(conn, userId, trackUpsert);
            });
            return granted;
        }

        public async UniTask<string> GetCharacterNameAsync(long userId)
        {
            return await backend.Db.ExecuteScalarAsync<string>(
                "SELECT character_name FROM users WHERE user_id = ?", userId);
        }

        public async UniTask<string> GetRedisValueAsync(string key)
        {
            return await backend.Db.ExecuteScalarAsync<string>(
                "SELECT value FROM redis WHERE key = ?", key);
        }

        public async UniTask<List<AuctionRedisKv>> GetRedisRowsByPrefixAsync(string prefix)
        {
            // ESCAPE guards '%'/'_' inside the prefix — key segments are numeric today, but the
            // guard keeps a future segment from silently widening the match.
            string escaped = prefix.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            return await backend.Db.QueryAsync<AuctionRedisKv>(
                "SELECT key, value FROM redis WHERE key LIKE ? ESCAPE '\\'", escaped + "%");
        }

        public async UniTask SaveReregisterAsync(
            long userId, IReadOnlyDictionary<int, long> spends,
            long id, long price, long createUnixSec, long expirationUnixSec)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // items (fee) → auctions UPDATE (guard).
                if (spends != null)
                {
                    foreach (KeyValuePair<int, long> kv in spends)
                    {
                        itemDb.DeductStack(conn, userId, kv.Key, kv.Value);
                    }
                }

                int affected = conn.Execute(
                    "UPDATE auctions SET price = ?, create_unix_sec = ?, expiration_unix_sec = ? " +
                    "WHERE user_id = ? AND id = ? AND bidder_user_id = 0",
                    price, createUnixSec, expirationUnixSec, userId, id);
                if (affected != 1)
                {
                    throw new System.InvalidOperationException(
                        $"auction reregister guard matched {affected} rows for id {id}");
                }
            });
        }
    }

    // The two-query board load result (active + settlement-relevant sales).
    public sealed class AuctionBoardRows
    {
        public List<AuctionRow> Active = new();
        public List<AuctionSaleRow> Sales = new();
    }

    // sqlite-net POCOs (primitive columns only; the model converts to wrappers/Secure*) —
    // the ShipyardRow convention. Public because they cross the ILocalAuctionDatabase boundary.
    public sealed class AuctionRow
    {
        [Column("user_id")]
        public long UserId { get; set; }

        [Column("id")]
        public long Id { get; set; }

        [Column("server_id")]
        public int ServerId { get; set; }

        [Column("seller_user_id")]
        public long SellerUserId { get; set; }

        // Denormalized at register time (go auctions.seller_name parity) — display-only.
        [Column("seller_name")]
        public string SellerName { get; set; }

        [Column("bidder_user_id")]
        public long BidderUserId { get; set; }

        [Column("product_category")]
        public int ProductCategory { get; set; }

        [Column("product_no")]
        public int ProductNo { get; set; }

        [Column("price")]
        public long Price { get; set; }

        [Column("count")]
        public int Count { get; set; }

        [Column("extra")]
        public string Extra { get; set; }

        // ACTIVATION (buyable-from) unix SECONDS — register time + the random cooldown,
        // NOT the row-insert instant (go create_dt parity).
        [Column("create_unix_sec")]
        public long CreateUnixSec { get; set; }

        [Column("expiration_unix_sec")]
        public long ExpirationUnixSec { get; set; }
    }

    // One redis-table row (the 시세 bucket read shape).
    public sealed class AuctionRedisKv
    {
        [Column("key")]
        public string Key { get; set; }

        [Column("value")]
        public string Value { get; set; }
    }

    public sealed class AuctionSaleRow
    {
        [Column("user_id")]
        public long UserId { get; set; }

        [Column("id")]
        public long Id { get; set; }

        [Column("server_id")]
        public int ServerId { get; set; }

        [Column("seller_user_id")]
        public long SellerUserId { get; set; }

        [Column("buyer_user_id")]
        public long BuyerUserId { get; set; }

        // 1 = sold (awaiting receiveProceeds), 2 = done (settled) — EAuctionState parity.
        [Column("state")]
        public int State { get; set; }

        [Column("product_category")]
        public int ProductCategory { get; set; }

        [Column("product_no")]
        public int ProductNo { get; set; }

        [Column("price")]
        public long Price { get; set; }

        [Column("count")]
        public int Count { get; set; }

        [Column("extra")]
        public string Extra { get; set; }

        [Column("create_unix_sec")]
        public long CreateUnixSec { get; set; }

        [Column("expiration_unix_sec")]
        public long ExpirationUnixSec { get; set; }

        [Column("transaction_unix_sec")]
        public long TransactionUnixSec { get; set; }
    }
}
#endif
