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

        // QueryProductNosMax caps the queryProducts product_nos name-search filter length.
        // INVARIANT: must stay >= the listable CMS row count so a legitimate name search can
        // never overflow (the go test TestAuctionQueryProductNosMaxInvariant enforces it on the
        // authoritative side). Protocol bound, not design data — deliberately NOT a CMS const.
        // SERVER-PARITY: go/lobbyd/world/wauction/auction.go#QueryProductNosMax — change both sides
        public const int QueryProductNosMax = 256;

        // The sale-price stats window in days (the uwo AuctionSalePricesChartMaxDisplayDays).
        // TEMPORARY code const: slated to move to the CMS Const table (the user batch-adds CMS
        // consts after this feature lands) — no logic may assume 28.
        // SERVER-PARITY: go/lobbyd/world/wauction/auction.go#SalePricesChartMaxDisplayDays — change both sides
        public const int SalePricesChartMaxDisplayDays = 28;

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

        // ------------------------------------------------------------------
        // Sale-price stats (시세) — the localbackend mirror of go wauction/saleprice.go.
        // Storage parity via the `redis(key, value)` SQLite table: SAME key strings
        // (auction:salePrices:{serverId}:{category}:{productNo}:{day}), value = JSON
        // {count, sum, min, max} — the go hash fields verbatim. Access is DIRECT redis-table
        // SQL at buy/query time — NO Secure* model, NO status-loader entry: unlike trade 시세
        // (which SETS buy/sell prices and therefore loads into a Secure* model at login),
        // these stats are DISPLAY-ONLY and gate nothing, so only the key/JSON storage
        // convention is borrowed. Semantic note (LOCALBACKEND_NO_COUNTERPART.md): localbackend
        // allows self-buy, so its 시세 includes the player's own sales.
        // ------------------------------------------------------------------

        // SalePriceDayOf maps a unix-seconds instant to its day-bucket index (unix days,
        // UTC-fixed — go SalePriceDayOf).
        public long SalePriceDayOf(long unixSec)
        {
            return unixSec / 86400L;
        }

        // SalePriceUnit is the recorded per-unit price: ceil(price/count) (go SalePriceUnit /
        // uwo auctionBuy.ts "판매 가격").
        public long SalePriceUnit(long price, int count)
        {
            return CeilDiv(price, count < 1 ? 1 : count);
        }

        // SalePriceKeyPrefix is the per-product key prefix (everything up to and including the
        // ':' before the day) — the browse key for one product's bucket family.
        public string SalePriceKeyPrefix(int serverId, int category, int productNo)
        {
            return $"auction:salePrices:{serverId}:{category}:{productNo}:";
        }

        // SalePriceKey is one day bucket's full key (go salePriceKey).
        public string SalePriceKey(int serverId, int category, int productNo, long day)
        {
            return SalePriceKeyPrefix(serverId, category, productNo) + day;
        }

        // FoldSalePriceBucketJson folds one sale into a bucket's JSON (null/empty = a fresh
        // bucket) and returns the updated JSON — the go salePriceRecordScript fold
        // (count+1, sum+unit, min/max).
        public string FoldSalePriceBucketJson(string existingJson, long unitPrice)
        {
            SalePriceBucketJson bucket = ParseSalePriceBucket(existingJson) ?? new SalePriceBucketJson();
            if (bucket.Count <= 0)
            {
                bucket.Count = 1;
                bucket.Sum = unitPrice;
                bucket.Min = unitPrice;
                bucket.Max = unitPrice;
            }
            else
            {
                bucket.Count += 1;
                bucket.Sum += unitPrice;
                if (unitPrice < bucket.Min)
                {
                    bucket.Min = unitPrice;
                }
                if (unitPrice > bucket.Max)
                {
                    bucket.Max = unitPrice;
                }
            }
            return JsonConvert.SerializeObject(bucket);
        }

        // ParseSalePriceBucket decodes one bucket's JSON; null on empty/corrupt (a corrupt
        // bucket is skipped rather than crashing a display-only read).
        public SalePriceBucketJson ParseSalePriceBucket(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return null;
            }
            try
            {
                return JsonConvert.DeserializeObject<SalePriceBucketJson>(json);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        // SERVER-PARITY: go/lobbyd/world/wauction/saleprice.go#QuerySalePrices — change both sides
        // BuildSalePriceStats aggregates the [today-N .. today] window (N+1 buckets, the go
        // inclusive range) from the loaded day→bucket map: the daily-average series (a saleless
        // day repeats the previous value; LEADING empty days are omitted) plus the overall
        // min / count-weighted ceil avg / max.
        public SalePriceStats BuildSalePriceStats(IReadOnlyDictionary<long, SalePriceBucketJson> buckets, long today)
        {
            var stats = new SalePriceStats { DailyAvgs = new List<long>() };
            long windowSum = 0;
            long windowCount = 0;

            for (long day = today - SalePricesChartMaxDisplayDays; day <= today; day++)
            {
                if (!buckets.TryGetValue(day, out SalePriceBucketJson bucket) ||
                    bucket == null || bucket.Count <= 0)
                {
                    if (stats.DailyAvgs.Count > 0)
                    {
                        stats.DailyAvgs.Add(stats.DailyAvgs[stats.DailyAvgs.Count - 1]);
                    }
                    continue;
                }

                stats.DailyAvgs.Add(CeilDiv(bucket.Sum, bucket.Count));
                windowSum += bucket.Sum;
                windowCount += bucket.Count;
                if (stats.Min == 0 || bucket.Min < stats.Min)
                {
                    stats.Min = bucket.Min;
                }
                if (bucket.Max > stats.Max)
                {
                    stats.Max = bucket.Max;
                }
            }

            if (windowCount > 0)
            {
                stats.Avg = CeilDiv(windowSum, windowCount);
                stats.Count = (int)windowCount;
            }
            return stats;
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

    // One 시세 day bucket — the go Redis hash fields verbatim (lowercase JSON keys keep the
    // stored value byte-comparable with the go side's field names).
    public sealed class SalePriceBucketJson
    {
        [JsonProperty("count")]
        public long Count { get; set; }

        [JsonProperty("sum")]
        public long Sum { get; set; }

        [JsonProperty("min")]
        public long Min { get; set; }

        [JsonProperty("max")]
        public long Max { get; set; }
    }

    // The aggregated 시세 window (go FSalePriceStats mirror) — all per-unit prices; a window
    // with no sales has Count 0, an empty series and zero min/avg/max.
    public sealed class SalePriceStats
    {
        public List<long> DailyAvgs;
        public long Min;
        public long Avg;
        public long Max;
        public int Count;
    }
}
#endif
