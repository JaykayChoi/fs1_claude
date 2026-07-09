#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Network;

namespace FS1.Backend.Local
{
    // The Auction domain's in-memory authoritative model — the localbackend mirror of the go
    // server's genv.FAuctionBoard (LOCALBACKEND.md §3/§4), holding the save's WHOLE board
    // (single-player: every listing is the save user's own, so "my board" == "the board").
    // Entries span BOTH tables: state listed = an `auctions` row; sold/done = an
    // `auction_sales` row (the uwo hot/cold split — see Migration_0017_Auctions).
    //
    // Loaded LAZILY by LocalAuctionBackend.StatusAsync (the go auction/status mirror — the
    // auction board is NOT part of the login status sweep), and required by the seller-side
    // mutations via the freshness stamp below.
    //
    // What is wrapped and why (STEAM_BUILD_MODE.md Layer 2 — all cheat-relevant):
    //   - Price: the Gold amount buy deducts and receiveProceeds credits — SecureLong.
    //   - Count: the escrowed stack size the delivery mail grants — SecureInt.
    //   - State: gates buy (listed only) / receiveProceeds (sold only) — SecureInt.
    //   - ProductNo: WHAT the escrow delivers — editing it would swap a cheap escrow into an
    //     expensive item at delivery — SecureInt.
    // The timestamps stay PLAIN wall-clock seconds: a system-clock rollback defeating the
    // activation/expiry gates is the same accepted casual-cheat hole as localbackend mail
    // expiry (see LocalMailBackend.NowSec) — not worth Secure* churn.
    public sealed class LocalAuctionModel
    {
        private readonly List<AuctionModelEntry> entries = new();

        // The save id this model was last loaded for — the localbackend freshness stamp
        // (LOCALBACKEND.md G1). Seller-side mutations reject InvalidState when it is null
        // (StatusAsync never ran — the go "board not loaded" gate) or != backend.ActiveSaveId.
        public SaveId? LoadedForSaveId { get; private set; }

        // Replaces the model with the active save's board rows — CLEAR-THEN-LOAD, stamping the
        // loaded save id. Active rows enter as listed; sale rows carry their own state.
        internal void LoadFrom(
            IEnumerable<AuctionRow> activeRows, IEnumerable<AuctionSaleRow> saleRows,
            SaveId? loadedForSaveId)
        {
            entries.Clear();

            if (activeRows != null)
            {
                foreach (AuctionRow row in activeRows)
                {
                    entries.Add(new AuctionModelEntry
                    {
                        Id = row.Id,
                        ServerId = row.ServerId,
                        SellerUserId = row.SellerUserId,
                        SellerName = row.SellerName,
                        BuyerUserId = 0,
                        BidderUserId = row.BidderUserId,
                        State = (SecureInt)(int)EAuctionState.Listed,
                        ProductCategory = row.ProductCategory,
                        ProductNo = (SecureInt)row.ProductNo,
                        Price = (SecureLong)row.Price,
                        Count = (SecureInt)row.Count,
                        Extra = row.Extra,
                        CreateUnixSec = row.CreateUnixSec,
                        ExpirationUnixSec = row.ExpirationUnixSec,
                        TransactionUnixSec = 0,
                    });
                }
            }

            if (saleRows != null)
            {
                foreach (AuctionSaleRow row in saleRows)
                {
                    entries.Add(new AuctionModelEntry
                    {
                        Id = row.Id,
                        ServerId = row.ServerId,
                        SellerUserId = row.SellerUserId,
                        // Archive rows carry no seller_name column on either runtime (they are
                        // always the viewer's own sales) — empty, never rendered.
                        SellerName = string.Empty,
                        BuyerUserId = row.BuyerUserId,
                        BidderUserId = 0,
                        State = (SecureInt)row.State,
                        ProductCategory = row.ProductCategory,
                        ProductNo = (SecureInt)row.ProductNo,
                        Price = (SecureLong)row.Price,
                        Count = (SecureInt)row.Count,
                        Extra = row.Extra,
                        CreateUnixSec = row.CreateUnixSec,
                        ExpirationUnixSec = row.ExpirationUnixSec,
                        TransactionUnixSec = row.TransactionUnixSec,
                    });
                }
            }

            LoadedForSaveId = loadedForSaveId;
        }

        // Finds the entry with the given listing id, or null when absent.
        internal AuctionModelEntry FindById(long id)
        {
            foreach (AuctionModelEntry entry in entries)
            {
                if (entry.Id == id)
                {
                    return entry;
                }
            }
            return null;
        }

        // Counts LISTED entries (expired-uncollected included — they still occupy slots), the
        // AuctionMaxListingsPerUser register gate (go wauction.CountListed mirror).
        internal int CountListed()
        {
            int count = 0;
            foreach (AuctionModelEntry entry in entries)
            {
                if ((int)entry.State == (int)EAuctionState.Listed)
                {
                    count++;
                }
            }
            return count;
        }

        // Register post-commit: appends the freshly-inserted listing (mutate-after-commit).
        internal void ApplyRegister(AuctionModelEntry entry)
        {
            entries.Add(entry);
        }

        // Buy post-commit: flip the entry sold (it moved auctions → auction_sales in the tx).
        internal void ApplyBuy(long id, long buyerUserId, long transactionUnixSec)
        {
            AuctionModelEntry entry = FindById(id);
            if (entry != null)
            {
                entry.State = (SecureInt)(int)EAuctionState.Sold;
                entry.BuyerUserId = buyerUserId;
                entry.TransactionUnixSec = transactionUnixSec;
            }
        }

        // Cancel post-commit: drop the entry (the active row was deleted; no archive trace).
        internal void ApplyCancel(long id)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].Id == id)
                {
                    entries.RemoveAt(i);
                    return;
                }
            }
        }

        // ReceiveProceeds post-commit: flip each sale done.
        internal void ApplyReceiveProceeds(IReadOnlyList<long> ids)
        {
            foreach (long id in ids)
            {
                AuctionModelEntry entry = FindById(id);
                if (entry != null)
                {
                    entry.State = (SecureInt)(int)EAuctionState.Done;
                }
            }
        }

        // Reregister post-commit: refresh the price + activation/expiry clock.
        internal void ApplyReregister(long id, long price, long createUnixSec, long expirationUnixSec)
        {
            AuctionModelEntry entry = FindById(id);
            if (entry != null)
            {
                entry.Price = (SecureLong)price;
                entry.CreateUnixSec = createUnixSec;
                entry.ExpirationUnixSec = expirationUnixSec;
            }
        }

        // Builds the PLAIN co.AuctionProduct DTO for one entry — the single Secure*→plain unwrap
        // (go wauction.ToProtoAuctionProduct mirror; zero timestamps emit 0).
        internal AuctionProduct ToWireDto(AuctionModelEntry entry)
        {
            return new AuctionProduct
            {
                Id = (AuctionProductId)(ulong)entry.Id,
                State = (EAuctionState)(int)entry.State,
                SellerUserId = (UserId)(uint)entry.SellerUserId,
                SellerName = entry.SellerName ?? string.Empty,
                BuyerUserId = (UserId)(uint)entry.BuyerUserId,
                ProductCategory = (EAuctionCategory)entry.ProductCategory,
                ProductNo = (ItemNo)(int)entry.ProductNo,
                Price = (I64Id)(long)entry.Price,
                Count = (int)entry.Count,
                Extra = entry.Extra ?? string.Empty,
                CreateTimeUnixSec = (I64Id)entry.CreateUnixSec,
                ExpirationTimeUnixSec = (I64Id)entry.ExpirationUnixSec,
                TransactionTimeUnixSec = (I64Id)entry.TransactionUnixSec,
            };
        }

        // Serializes the whole board in a DETERMINISTIC order (newest activation first, id
        // tiebreaker — go wauction.ToProtoMyProducts mirror).
        internal List<AuctionProduct> ToStatusDtos()
        {
            var sorted = new List<AuctionModelEntry>(entries);
            sorted.Sort((a, b) =>
            {
                if (a.CreateUnixSec != b.CreateUnixSec)
                {
                    return b.CreateUnixSec.CompareTo(a.CreateUnixSec);
                }
                return b.Id.CompareTo(a.Id);
            });

            var result = new List<AuctionProduct>(sorted.Count);
            foreach (AuctionModelEntry entry in sorted)
            {
                result.Add(ToWireDto(entry));
            }
            return result;
        }
    }

    // One board listing in the in-memory model. internal model-only type (the LocalItemModel
    // ItemModelEntry convention) — the backend/world (same assembly) read the plain fields to
    // build DTOs; the cheat-relevant numerics are Secure*-wrapped.
    internal sealed class AuctionModelEntry
    {
        public long Id;
        public int ServerId;
        public long SellerUserId;
        // Display-only (register-time denormalization) — plain by design, not cheat-relevant.
        public string SellerName;
        public long BuyerUserId;
        public long BidderUserId;
        public SecureInt State;
        public int ProductCategory;
        public SecureInt ProductNo;
        public SecureLong Price;
        public SecureInt Count;
        public string Extra;
        public long CreateUnixSec;
        public long ExpirationUnixSec;
        public long TransactionUnixSec;
    }
}
#endif
