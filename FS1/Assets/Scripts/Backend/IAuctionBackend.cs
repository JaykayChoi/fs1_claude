using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend
{
    // Domain port for the auction (거래소) — the fixed-price player marketplace ported from the
    // uwo CashMarket ("auction" is the symbolic name; there is no bidding). Mirrors ILobbyClient
    // 1:1; LocalAuctionBackend owns the localbackend authority (validate against its in-memory
    // Secure* model, persist, publish the same L2C the go server returns).
    //
    // Item delivery is MAIL-BORNE by design: buy/cancel never grant into the itemstore — they
    // create a delivery mail (MailNoAuctionBuy / MailNoAuctionCancel) whose attachment carries
    // the product, and the acquisition semantics (storage gate, GetItem accumulation, users.level
    // Part D) run at mail receive. receiveProceeds credits Gold directly (explicit-collect).
    public interface IAuctionBackend
    {
        // Whether THIS authority permits buying one's own listing. The go server blocks it
        // (AuctionCannotBuyOwn — no legitimate purpose with a single internal currency); the
        // localbackend allows it (single-user build — blocking would make buy untestable and
        // unplayable there). Exposing the policy as a port capability keeps the client guard
        // mode-agnostic: the ViewModel blocks a self-buy only when !AllowsSelfBuy, and never
        // consults BuildMode (STEAM_BUILD_MODE client mode-agnosticism).
        bool AllowsSelfBuy { get; }

        // auction/status: load MY board — every LISTED (expired-uncollected included) and SOLD
        // listing, plus DONE history within AuctionHistoryLimitDay. Server-authoritative reload
        // on EVERY call (other users' buys flip my rows while I am online). Required before the
        // seller-side mutations (register/cancel/reregister) — they reject InvalidState without it.
        UniTask<NetworkResponse<AuctionStatus>> StatusAsync(
            Action<AuctionStatus> onSuccess = null,
            Action<Proto> onError = null);

        // auction/register: escrow the product out of the warehouse, charge the listing fee
        // (AuctionListingFeePermil), and create the LISTED row. Stackable (category item)
        // listings identify by productNo+count (itemId 0); unique listings by itemId
        // (productNo 0, count 1). price is the listing TOTAL in Gold, bounded by
        // AuctionPriceMin..AuctionPriceMax.
        UniTask<NetworkResponse<AuctionRegister>> RegisterAsync(
            EAuctionCategory category, ItemNo productNo, ItemId itemId, long price, int count,
            Action<AuctionRegister> onSuccess = null,
            Action<Proto> onError = null);

        // auction/queryProducts: browse the server's marketplace board — category + sort policy +
        // 1-based page (AuctionProductsPerPage per page). last_page: 0 = full page (more may
        // exist), >0 = the last page number. productNos is the name-search filter (null/empty =
        // unfiltered): the caller resolves the search text against localized CMS item names into
        // a product-no list; paging + last_page then describe the FILTERED set, so infinite
        // scroll keeps working inside a search. List length is bounded by
        // LocalAuctionWorld.QueryProductNosMax (invariant: > the listable CMS row count, so a
        // legitimate search can never overflow).
        UniTask<NetworkResponse<AuctionQueryProducts>> QueryProductsAsync(
            EAuctionCategory category, EAuctionSortPolicy sortPolicy, int page,
            IReadOnlyList<ItemNo> productNos = null,
            Action<AuctionQueryProducts> onSuccess = null,
            Action<Proto> onError = null);

        // auction/querySalePrices: the trailing SalePricesChartMaxDisplayDays(+today) window of
        // PER-UNIT transaction price stats for one product — the daily-average series plus
        // overall min/avg/max (all zero / empty series when the product has no sale history).
        // Feeds the buy popup and the sell panel's 시세 box.
        UniTask<NetworkResponse<AuctionQuerySalePrices>> QuerySalePricesAsync(
            EAuctionCategory category, ItemNo productNo,
            Action<AuctionQuerySalePrices> onSuccess = null,
            Action<Proto> onError = null);

        // auction/buy: pay the listing price in Gold; the product arrives as a delivery mail.
        // The go server rejects buying one's own listing (AuctionCannotBuyOwn); the localbackend
        // ALLOWS self-purchase (single-user build — intentional divergence).
        UniTask<NetworkResponse<AuctionBuy>> BuyAsync(
            AuctionProductId id,
            Action<AuctionBuy> onSuccess = null,
            Action<Proto> onError = null);

        // auction/cancel: retrieve my LISTED (expired included) listing — the escrow returns as
        // a mail attachment and the row is deleted. The listing fee is not refunded.
        UniTask<NetworkResponse<AuctionCancel>> CancelAsync(
            AuctionProductId id,
            Action<AuctionCancel> onSuccess = null,
            Action<Proto> onError = null);

        // auction/receiveProceeds: collect the settlement of my SOLD listings — each transitions
        // SOLD→DONE and price − SaleCommission(price) Gold is credited directly.
        UniTask<NetworkResponse<AuctionReceiveProceeds>> ReceiveProceedsAsync(
            List<AuctionProductId> ids,
            Action<AuctionReceiveProceeds> onSuccess = null,
            Action<Proto> onError = null);

        // auction/reregister: relist my EXPIRED listing with a new price — the listing fee is
        // charged again and the activation/expiry clock restarts.
        UniTask<NetworkResponse<AuctionReregister>> ReregisterAsync(
            AuctionProductId id, long price,
            Action<AuctionReregister> onSuccess = null,
            Action<Proto> onError = null);
    }
}
