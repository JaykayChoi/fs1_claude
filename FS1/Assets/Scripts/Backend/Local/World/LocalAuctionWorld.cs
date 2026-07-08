#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Cms;
using Newtonsoft.Json;

namespace FS1.Backend.Local.World
{
    // SERVER-PARITY: go/lobbyd/world/wauction/auction.go#ListableItemTypes — change both sides
    // The localbackend `world/wauction` mirror — method names map 1:1 to the go package
    // (LOCALBACKEND.md §2 world-tier). Owns the auction economy math (listing fee / sale
    // commission / price bounds), the listable-itemtype register gate, and the unique-listing
    // extra (de)serialization. Pure helpers over CMS consts — no model of its own (the board
    // model is LocalAuctionModel; the backend owns tx/lock/publish/freshness).
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go wauction package also owns the Redis ZSET
    // browse index (index.go). The localbackend has no Redis — browse queries run directly on
    // the SQLite `auctions` table (LocalAuctionDatabase.QueryActiveAsync, ORDER BY in SQL);
    // only the ordering + activation/expiry semantics are mirrored, not the storage. Recorded
    // in LOCALBACKEND_NO_COUNTERPART.md (의도적 분기).
    public sealed class LocalAuctionWorld
    {
        // The register gate: an item may be listed ONLY when its item_type is in this set —
        // v1 allows goods only; enabling another type later is a one-entry change here (+ the
        // same entry on the go twin). Static readonly (not const) so the editor test runner can
        // temporarily extend it to exercise the unique paths, mirroring the go var.
        // SERVER-PARITY: go/lobbyd/world/wauction/auction.go#ListableItemTypes — change both sides
        public static readonly HashSet<EItemType> ListableItemTypes = new()
        {
            EItemType.Goods,
        };

        // IsListable reports whether this item row may be registered (the itemtype gate;
        // rejection surfaces as EErrorCode.AuctionCannotUse at the backend).
        public bool IsListable(CmsItemRow row)
        {
            return row != null && ListableItemTypes.Contains(row.ItemType);
        }

        // ListingFee: ceil(price × AuctionListingFeePermil / 1000) Gold, charged on register AND
        // reregister, non-refundable. Permil <= 0 disables the fee entirely.
        public long ListingFee(long price)
        {
            long permil = AuctionListingFeePermil.Value;
            if (permil <= 0)
            {
                return 0;
            }
            return CeilDiv(price * permil, 1000);
        }

        // SaleCommission: ceil(price × AuctionSaleCommissionPermil / 1000) Gold, deducted from
        // the seller's proceeds at receiveProceeds.
        public long SaleCommission(long price)
        {
            long permil = AuctionSaleCommissionPermil.Value;
            if (permil <= 0)
            {
                return 0;
            }
            return CeilDiv(price * permil, 1000);
        }

        // IsPriceInBounds: the GLOBAL AuctionPriceMin/Max bounds on the listing TOTAL price.
        // A bound of 0 means unbounded on that side; price must always be >= 1.
        public bool IsPriceInBounds(long price)
        {
            if (price < 1)
            {
                return false;
            }
            long min = AuctionPriceMin.Value;
            if (min > 0 && price < min)
            {
                return false;
            }
            long max = AuctionPriceMax.Value;
            if (max > 0 && price > max)
            {
                return false;
            }
            return true;
        }

        // MarshalExtra serializes a unique instance's state into the listing extra JSON
        // (go FAuctionExtra {lv, opt} — the same field names, so a listing round-trips
        // byte-compatibly between the runtimes' schemas).
        public string MarshalExtra(int lv, string opt)
        {
            return JsonConvert.SerializeObject(new AuctionExtraJson { Lv = lv, Opt = opt ?? string.Empty });
        }

        // UnmarshalExtra parses a listing's extra JSON back into the unique state; false on
        // null/corrupt extra (the backend rejects Unavailable, mirroring go).
        public bool UnmarshalExtra(string extra, out int lv, out string opt)
        {
            lv = 0;
            opt = string.Empty;
            if (string.IsNullOrEmpty(extra))
            {
                return false;
            }
            try
            {
                AuctionExtraJson parsed = JsonConvert.DeserializeObject<AuctionExtraJson>(extra);
                if (parsed == null)
                {
                    return false;
                }
                lv = parsed.Lv;
                opt = parsed.Opt ?? string.Empty;
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        // SERVER-PARITY: go/lobbyd/world/wauction/auction.go#AttachmentFromProduct — change both sides
        // AttachmentFromEntry builds the delivery-mail attachment for a listing (buy → buyer,
        // cancel → seller): the ONE attachment entry carrying the escrowed product. A unique
        // listing rides as amount 1 + lv/opt. Returns null on corrupt unique extra.
        internal List<AttachmentJson> AttachmentFromEntry(AuctionModelEntry entry)
        {
            var item = new AttachmentJson
            {
                No = (int)entry.ProductNo,
                Amount = (int)entry.Count,
            };
            if (entry.ProductCategory == (int)EAuctionCategory.Unique)
            {
                if (!UnmarshalExtra(entry.Extra, out int lv, out string opt))
                {
                    return null;
                }
                item.Amount = 1;
                item.Lv = lv;
                item.Opt = opt;
            }
            return new List<AttachmentJson> { item };
        }

        private static long CeilDiv(long a, long b)
        {
            return (a + b - 1) / b;
        }

        // The extra JSON shape — field names match the go FAuctionExtra json tags.
        private sealed class AuctionExtraJson
        {
            [JsonProperty("lv")]
            public int Lv { get; set; }

            [JsonProperty("opt")]
            public string Opt { get; set; }
        }
    }
}
#endif
