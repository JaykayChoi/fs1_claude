// Package wauction implements the Auction (fixed-price player marketplace) domain: listing id
// minting, the listable-itemtype register gate, economy formulas (listing fee / sale
// commission / price bounds), unique-item extra (de)serialization, seller-board memory
// mutators, and proto converters. The Redis browse index lives in index.go.
//
// Ported from reference/old_uwo CashMarket (lobbyd auction.ts + packetHandler/common/
// auction*.ts) and adapted to lobbyd conventions: a single global `auctions` table with
// MySQL as source of truth, escrow value flow in ONE gDbe batch per operation, and the
// conditional-UPDATE buy guard replacing the reference's bidderUserId lock (GO_RULE.md
// §RDB Locking Order, `auctions` entry).
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalAuctionWorld.cs#LocalAuctionWorld — change both sides
package wauction

import (
	"encoding/json"
	"fmt"
	"fs1/cms"
	"fs1/common/sqflake"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"slices"
)

// FAuctionExtra is the `auctions.extra` JSON payload for a UNIQUE-category listing: the full
// unique-item state captured at register time and reconstructed on buy (grant to buyer) or
// cancel (return to seller). Stackable listings store no extra (empty string / DB NULL).
// Opt carries the item's raw opt JSON string (genv.FUniqueItem.Opt) verbatim — it is decoded
// against the item row via witem.UnmarshalUniqueItemOpt only at reconstruction time.
type FAuctionExtra struct {
	Lv  int32  `json:"lv"`
	Opt string `json:"opt"`
}

// ListableItemTypes is the register gate: an item may be listed on the marketplace ONLY when
// its cms item_type is in this set. v1 allows `goods` only; enabling another type later is a
// one-entry change here (+ the same entry on the localbackend twin). A var (not const) so
// tests can temporarily extend it to exercise the unique-item machinery, which is fully
// implemented but unreachable through the goods-only gate.
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalAuctionWorld.cs#ListableItemTypes — change both sides
var ListableItemTypes = map[cms.EItemType]bool{
	cms.ItemTypeGoods: true,
}

// QueryProductNosMax caps the queryProducts product_nos name-search filter length.
// INVARIANT: must stay >= the goods CMS row count — the client builds the filter by matching
// the search text against every goods name, so a legitimate search can only stay under the
// cap while this holds (TestAuctionQueryProductNosMaxInvariant enforces it); anything beyond
// the cap is a crafted packet and rejects InvalidParam. Protocol bound, not design data —
// deliberately NOT a CMS const.
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalAuctionWorld.cs#QueryProductNosMax — change both sides
const QueryProductNosMax = 256

// SalePricesChartMaxDisplayDays is the sale-price stats window in days (the uwo
// cms.Define.AuctionSalePricesChartMaxDisplayDays). TEMPORARY code const: slated to move to
// the CMS Const table as AuctionSalePricesChartMaxDisplayDays (the user batch-adds CMS
// consts after this feature lands) — keep the value design-tunable in spirit, no logic may
// assume 28.
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalAuctionWorld.cs#SalePricesChartMaxDisplayDays — change both sides
const SalePricesChartMaxDisplayDays = 28

// gAuctionIdGen mints globally-unique auction listing ids. The auctions table is GLOBAL
// (PK = id, not (user_id, id)), so ids must be unique across every user and lobbyd node —
// sqflake with the node id provides that, mirroring wfleet's ship_id generator.
var gAuctionIdGen *sqflake.FGen

// Init sets up the sqflake id generator for auction listing ids. Must be called from
// world.Init after gconf.SqflakeNodeId is populated. Mirrors wfleet.Init.
func Init() {
	gAuctionIdGen = sqflake.NewGen(gconf.SqflakeNodeId)
}

// GenId produces a new unique auction listing id.
func GenId() cms.FAuctionProductId {
	return cms.FAuctionProductId(gAuctionIdGen.Next())
}

// IsListable reports whether this item row may be registered on the marketplace (the
// itemtype gate). Rejection surfaces as CodeAuctionCannotUse at the route.
func IsListable(row *cms.FItemRow) bool {
	return row != nil && ListableItemTypes[row.ItemType]
}

// ListingFee is the Gold fee charged on register AND reregister, non-refundable on
// cancel/expiry: ceil(price × AuctionListingFeePermil / 1000). Permil <= 0 disables the
// fee entirely (no charge, no vault write).
func ListingFee(price int64) int64 {
	permil := int64(cms.AuctionListingFeePermil)
	if permil <= 0 {
		return 0
	}
	return ceilDiv(price*permil, 1000)
}

// SaleCommission is the Gold commission deducted from the seller's proceeds at
// receiveProceeds: ceil(price × AuctionSaleCommissionPermil / 1000).
func SaleCommission(price int64) int64 {
	permil := int64(cms.AuctionSaleCommissionPermil)
	if permil <= 0 {
		return 0
	}
	return ceilDiv(price*permil, 1000)
}

// IsPriceInBounds validates a listing price against the GLOBAL bounds
// AuctionPriceMin/AuctionPriceMax (these replaced the per-item CMS bounds of the original
// design). A bound set to 0 means "unbounded" on that side; price must always be >= 1
// (a 0-price listing is nonsensical and would make the fee/commission math degenerate).
func IsPriceInBounds(price int64) bool {
	if price < 1 {
		return false
	}
	if min := int64(cms.AuctionPriceMin); min > 0 && price < min {
		return false
	}
	if max := int64(cms.AuctionPriceMax); max > 0 && price > max {
		return false
	}
	return true
}

// MarshalExtra serializes a unique item's state into the listing extra JSON.
func MarshalExtra(item *genv.FUniqueItem) (string, error) {
	data, err := json.Marshal(&FAuctionExtra{
		Lv:  int32(item.Lv),
		Opt: item.Opt,
	})
	if err != nil {
		return "", fmt.Errorf("cannot marshal auction extra: %w", err)
	}
	return string(data), nil
}

// UnmarshalExtra parses a listing's extra JSON back into the unique-item state.
func UnmarshalExtra(extra string) (*FAuctionExtra, error) {
	out := &FAuctionExtra{}
	if err := json.Unmarshal([]byte(extra), out); err != nil {
		return nil, fmt.Errorf("cannot unmarshal auction extra: %w", err)
	}
	return out, nil
}

// AttachmentFromProduct builds the mail attachment that delivers this listing's product
// (buy → buyer, cancel → seller). Item delivery is ALWAYS mail-borne — the auction never
// grants into the itemstore directly, so acquisition semantics (storage gate, GetItem
// accumulation, users.level Part D) live entirely in the mail receive path. A unique
// listing rides as amount 1 + lv/opt (wmail.ResolveAttachment reconstructs the instance).
func AttachmentFromProduct(p *genv.FAuctionProduct) ([]co.FStackDropItem, error) {
	item := co.FStackDropItem{
		No:     p.ProductNo,
		Amount: cms.FI64Id(p.Count),
	}
	if p.ProductCategory == cms.AuctionCategoryUnique {
		ex, err := UnmarshalExtra(p.Extra)
		if err != nil {
			return nil, err
		}
		item.Amount = 1
		item.Lv = ex.Lv
		item.Opt = ex.Opt
	}
	return []co.FStackDropItem{item}, nil
}

// ToProtoAuctionProduct serializes one listing for the wire (zero times → 0 per the
// _dt↔Time↔_unix_sec convention).
func ToProtoAuctionProduct(p *genv.FAuctionProduct) co.FAuctionProduct {
	out := co.FAuctionProduct{
		Id:              p.Id,
		State:           p.State,
		SellerUserId:    p.SellerUserId,
		SellerName:      p.SellerName,
		BuyerUserId:     p.BuyerUserId,
		ProductCategory: p.ProductCategory,
		ProductNo:       p.ProductNo,
		Price:           cms.FI64Id(p.Price),
		Count:           p.Count,
		Extra:           p.Extra,
	}
	if !p.CreateTime.IsZero() {
		out.CreateTimeUnixSec = cms.FI64Id(p.CreateTime.Unix())
	}
	if !p.ExpirationTime.IsZero() {
		out.ExpirationTimeUnixSec = cms.FI64Id(p.ExpirationTime.Unix())
	}
	if !p.TransactionTime.IsZero() {
		out.TransactionTimeUnixSec = cms.FI64Id(p.TransactionTime.Unix())
	}
	return out
}

// ToProtoMyProducts serializes the seller board in a DETERMINISTIC order (newest activation
// first, id as tiebreaker) — map iteration alone would reshuffle the client's list per call.
func ToProtoMyProducts(board *genv.FAuctionBoard) []co.FAuctionProduct {
	products := make([]*genv.FAuctionProduct, 0, len(board.MyProducts))
	for _, p := range board.MyProducts {
		products = append(products, p)
	}
	slices.SortFunc(products, func(a, b *genv.FAuctionProduct) int {
		if !a.CreateTime.Equal(b.CreateTime) {
			if a.CreateTime.After(b.CreateTime) {
				return -1
			}
			return 1
		}
		// ids are large sqflake values — compare directly (a subtraction could overflow).
		if a.Id > b.Id {
			return -1
		}
		if a.Id < b.Id {
			return 1
		}
		return 0
	})

	out := make([]co.FAuctionProduct, 0, len(products))
	for _, p := range products {
		out = append(out, ToProtoAuctionProduct(p))
	}
	return out
}

// CountListed counts the seller's LISTED entries (expired-but-uncollected ones included —
// they still occupy a slot until cancel/reregister) for the AuctionMaxListingsPerUser gate.
func CountListed(board *genv.FAuctionBoard) int {
	n := 0
	for _, p := range board.MyProducts {
		if p.State == cms.AuctionStateListed {
			n++
		}
	}
	return n
}

// ceilDiv is integer ceil(a/b) for non-negative a and positive b.
func ceilDiv(a, b int64) int64 {
	return (a + b - 1) / b
}
