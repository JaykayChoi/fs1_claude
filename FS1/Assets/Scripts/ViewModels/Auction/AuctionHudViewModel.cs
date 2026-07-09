using System;
using System.Collections;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Models;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;

namespace FS1.ViewModels.Auction
{
    /// <summary>
    /// The four sidebar sections of the 거래소 (auction) HUD. Buy browses the
    /// marketplace; Sell registers storage goods; Listings manages my active + sold
    /// rows; History shows collected (DONE) settlements.
    /// </summary>
    public enum AuctionSection
    {
        Buy,
        Sell,
        Listings,
        History,
    }

    /// <summary>
    /// Pure presentation state + async workflows for the auction HUD. Holds NO UI
    /// Toolkit types — <see cref="Views.Auction.AuctionHudView"/> owns every
    /// VisualElement and reacts to the events raised here. Every guard / fee
    /// calculation lives in a pure, testable method so the View stays a thin adapter.
    ///
    /// Board freshness: the go server (and localbackend) reject the seller mutations
    /// (register / cancel / reregister / receiveProceeds) with InvalidState unless the
    /// board was loaded via <see cref="RefreshBoardAsync"/> first. <see cref="OpenAsync"/>
    /// always loads it on entry, and every mutation re-loads it on success, so the
    /// board is always fresh before the next mutation.
    /// </summary>
    public sealed class AuctionHudViewModel : IDisposable
    {
        // Goods (상품) is the only category shipped this pass (선박/아이템 deferred), so
        // every browse / register call fixes the category to Item and the sort to Recent
        // (no sort toggle in this pass).
        private const EAuctionCategory Category = EAuctionCategory.Item;
        private const EAuctionSortPolicy Sort = EAuctionSortPolicy.Recent;

        private readonly IAuctionBackend auctionBackend;
        private readonly IItemStore itemStore;
        private readonly ICmsProvider cms;
        private readonly AccountStore accountStore;

        // ── Browse (Buy) accumulation ──
        // Grown IN PLACE (never reassigned) so the ListView.itemsSource reference the
        // View binds once stays valid across appends. Reset on search change, section
        // re-enter, and HUD open; its ceiling is the world's active-listing count
        // (ListView virtualization bounds render cost, this bounds the data cost).
        private readonly List<AuctionProduct> browseRows = new();

        // Name-search filter resolved from the search box (null = unfiltered). Sent as
        // productNos on QueryProductsAsync so paging + LastPage describe the FILTERED set.
        private List<ItemNo> searchFilter;

        // True when the current (non-empty) query matched ZERO goods: the empty state is
        // shown WITHOUT a server round-trip — a filter of "nothing" must never be sent as
        // "everything".
        private bool searchNoMatch;

        private string searchQuery = string.Empty;

        // LastPage semantics: 0 = the last fetch returned a full page (more may exist);
        // >0 = we reached the last page and must stop. Starts 0 so the first fetch runs.
        private int lastPageFlag;
        private int nextPage = 1;
        private bool isFetching;

        // True from a browse reset until the first page resolves — suppresses the "no
        // results" empty state during the loading window (SaveListView idiom).
        private bool isBrowseLoading;

        // ── Board slices (from StatusAsync) ──
        private readonly List<AuctionProduct> listedRows = new();
        private readonly List<AuctionProduct> soldRows = new();
        private readonly List<AuctionProduct> doneRows = new();

        // ── Sell selection ──
        // Distinct STORAGE goods ItemNos with a positive owned amount — the sell grid.
        private readonly List<ItemNo> sellableGoods = new();
        private ItemNo? selectedSellItem;
        private long sellUnitPrice;
        private int sellQty = 1;

        // Per-ItemNo 시세 cache (per-unit stats). A fetched entry may be all-zero (no
        // history) — cached anyway so the same product is queried once per HUD session.
        private readonly Dictionary<int, AuctionQuerySalePrices> salePricesCache = new();

        private AuctionSection currentSection = AuctionSection.Buy;

        public AuctionHudViewModel(
            IAuctionBackend auctionBackend,
            IItemStore itemStore,
            ICmsProvider cms,
            AccountStore accountStore)
        {
            this.auctionBackend = auctionBackend;
            this.itemStore = itemStore;
            this.cms = cms;
            this.accountStore = accountStore;

            // The sell grid mirrors current storage; a mutation elsewhere (register spends
            // goods, a mail receive grants them) flows in via ItemStore's L2C-driven event.
            itemStore.ItemsChanged += OnItemsChanged;
        }

        // ── Events (the View repaints the relevant region on each) ──

        // Active section changed — the View swaps which section container is visible.
        public event Action SectionChanged;

        // Browse rows changed. The bool is wasReset: true → the View rebuilds the ListView
        // and scrolls to top (search / section change); false → RefreshItems only (append
        // / row removed after buy), preserving scroll position for infinite scroll.
        public event Action<bool> BrowseChanged;

        // Board slices (listed / sold / done) changed.
        public event Action BoardChanged;

        // Sell panel state (selection / price / qty / 시세 / inventory) changed.
        public event Action SellChanged;

        // ── Browse (Buy) ──

        public AuctionSection CurrentSection => currentSection;
        public IReadOnlyList<AuctionProduct> BrowseRows => browseRows;

        // The concrete backing list for ListView.itemsSource. Same instance for the VM's
        // lifetime (mutated in place), so the View binds it once.
        public IList BrowseItemsSource => browseRows;

        public bool IsBrowseLoading => isBrowseLoading;
        public bool IsFetching => isFetching;

        // Whether another page may be fetched: only in Buy, not already fetching, the last
        // page not yet reached, and not a no-match search.
        public bool CanFetchMore =>
            currentSection == AuctionSection.Buy && !isFetching && lastPageFlag == 0 && !searchNoMatch;

        public string SearchQuery => searchQuery;

        // ── Board ──

        public IReadOnlyList<AuctionProduct> ListedRows => listedRows;
        public IReadOnlyList<AuctionProduct> SoldRows => soldRows;
        public IReadOnlyList<AuctionProduct> DoneRows => doneRows;
        public bool HasSoldRows => soldRows.Count > 0;

        // The 판매 물품 nav badge = every occupied listing slot (listed incl. expired +
        // sold-awaiting-collect), which is also what the AuctionMaxListingsPerUser cap counts.
        public int ListingsBadgeCount => listedRows.Count + soldRows.Count;

        // ── Sell ──

        public IReadOnlyList<ItemNo> SellableGoods => sellableGoods;
        public ItemNo? SelectedSellItem => selectedSellItem;
        public bool HasSellSelection => selectedSellItem.HasValue;
        public long SellUnitPrice => sellUnitPrice;
        public int SellQty => sellQty;

        public long SellOwned =>
            selectedSellItem.HasValue ? itemStore.GetItemAmount(selectedSellItem.Value) : 0;

        /// <summary>Owned storage amount of a goods item — the sell grid cell badge.</summary>
        public long OwnedOf(ItemNo no) => itemStore.GetItemAmount(no);

        // The total listing price (RegisterAsync takes the TOTAL, not the per-unit price).
        public long SellGross => sellUnitPrice * sellQty;
        public long SellListingFee => FeeOf(SellGross, AuctionListingFeePermil.Value);
        public long SellCommission => FeeOf(SellGross, AuctionSaleCommissionPermil.Value);
        public long SellPayout => SellGross - SellCommission;

        // ── Capability / identity ──

        public UserId MyUserId => accountStore.UserId;
        public bool AllowsSelfBuy => auctionBackend.AllowsSelfBuy;

        public bool IsMine(AuctionProduct product) =>
            product != null && product.SellerUserId.Value == accountStore.UserId.Value;

        public void Dispose()
        {
            itemStore.ItemsChanged -= OnItemsChanged;
        }

        // ── Open / section entry ──

        /// <summary>
        /// Entry point run each time the HUD opens: reset to the Buy section with an empty
        /// search, then load the board and the first browse page in parallel (spec).
        /// </summary>
        public async UniTask OpenAsync()
        {
            currentSection = AuctionSection.Buy;
            searchQuery = string.Empty;
            searchFilter = null;
            searchNoMatch = false;
            selectedSellItem = null;
            salePricesCache.Clear();
            RefreshSellInventory();
            SectionChanged?.Invoke();

            await UniTask.WhenAll(RefreshBoardAsync(), ResetBrowseAndFetchAsync());
        }

        /// <summary>
        /// Switch the active section and load whatever that section needs: Buy re-applies
        /// the current search (fresh browse), Sell rebuilds the storage grid, and
        /// Listings / History reload the board.
        /// </summary>
        public async UniTask EnterSectionAsync(AuctionSection section)
        {
            currentSection = section;
            // Selecting a nav clears the cross-section sell selection (design behavior).
            selectedSellItem = null;
            SectionChanged?.Invoke();

            switch (section)
            {
                case AuctionSection.Buy:
                    await ApplySearchAsync(searchQuery);
                    break;
                case AuctionSection.Sell:
                    RefreshSellInventory();
                    SellChanged?.Invoke();
                    break;
                default:
                    await RefreshBoardAsync();
                    break;
            }
        }

        // ── Search ──

        /// <summary>
        /// Resolve the query against localized goods names and reset the browse to the
        /// filtered first page. A query that matches nothing shows the empty state without
        /// contacting the server.
        /// </summary>
        public async UniTask ApplySearchAsync(string query)
        {
            searchQuery = query ?? string.Empty;
            ResolveSearchFilter();

            if (searchNoMatch)
            {
                browseRows.Clear();
                lastPageFlag = 1; // stop — nothing to page through
                isBrowseLoading = false;
                BrowseChanged?.Invoke(true);
                return;
            }

            await ResetBrowseAndFetchAsync();
        }

        /// <summary>Re-resolve the active query on a locale change (localized names shift).</summary>
        public UniTask ReapplySearchAsync() => ApplySearchAsync(searchQuery);

        private void ResolveSearchFilter()
        {
            string q = searchQuery.Trim();
            if (q.Length == 0)
            {
                searchFilter = null;
                searchNoMatch = false;
                return;
            }

            // Enumerate goods rows once, matching the CURRENT-locale display name. Re-run on
            // OnLocaleChanged (the View calls ReapplySearchAsync) so KO↔EN switches re-filter.
            var matches = new List<ItemNo>();
            foreach (CmsItemRow row in cms.GetAllItemRows())
            {
                if (row == null || row.ItemType != EItemType.Goods)
                {
                    continue;
                }
                string name = row.Name;
                if (!string.IsNullOrEmpty(name) &&
                    name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    matches.Add(new ItemNo(row.No));
                }
            }

            searchFilter = matches;
            searchNoMatch = matches.Count == 0;
        }

        private async UniTask ResetBrowseAndFetchAsync()
        {
            browseRows.Clear();
            lastPageFlag = 0;
            nextPage = 1;
            isBrowseLoading = true;
            // Rebuild the (now empty) list + scroll to top; the loading flag keeps the empty
            // state hidden until the first page resolves.
            BrowseChanged?.Invoke(true);
            await FetchNextPageAsync();
        }

        /// <summary>
        /// Fetch and append the next browse page. Guarded so a concurrent scroll trigger,
        /// a reached-last-page, or a no-match search cannot double-fetch.
        /// </summary>
        public async UniTask FetchNextPageAsync()
        {
            if (!CanFetchMore)
            {
                return;
            }

            isFetching = true;
            int page = nextPage;
            try
            {
                NetworkResponse<AuctionQueryProducts> resp =
                    await auctionBackend.QueryProductsAsync(Category, Sort, page, searchFilter);
                if (resp.IsSuccess && resp.Data != null)
                {
                    if (resp.Data.Products != null)
                    {
                        browseRows.AddRange(resp.Data.Products);
                    }
                    lastPageFlag = resp.Data.LastPage;
                    nextPage = page + 1;
                }
            }
            finally
            {
                isFetching = false;
                isBrowseLoading = false;
            }

            BrowseChanged?.Invoke(false);
        }

        // ── Board (Sell / Listings / History) ──

        /// <summary>Reload MY board and split it into listed / sold / done slices.</summary>
        public async UniTask RefreshBoardAsync()
        {
            NetworkResponse<AuctionStatus> resp = await auctionBackend.StatusAsync();
            if (resp.IsSuccess && resp.Data != null)
            {
                SplitBoard(resp.Data.Products);
            }
            BoardChanged?.Invoke();
        }

        private void SplitBoard(List<AuctionProduct> products)
        {
            listedRows.Clear();
            soldRows.Clear();
            doneRows.Clear();
            if (products == null)
            {
                return;
            }
            foreach (AuctionProduct p in products)
            {
                switch (p.State)
                {
                    case EAuctionState.Listed:
                        listedRows.Add(p);
                        break;
                    case EAuctionState.Sold:
                        soldRows.Add(p);
                        break;
                    case EAuctionState.Done:
                        doneRows.Add(p);
                        break;
                    default:
                        break;
                }
            }
        }

        // ── Sell selection / config ──

        private void RefreshSellInventory()
        {
            sellableGoods.Clear();
            var seen = new HashSet<int>();
            foreach (Item item in itemStore.Items)
            {
                CmsItemRow row = cms.GetItem(item.No);
                // STORAGE goods only — cargo/ship-held items are a different inventory and
                // the server's register validation lists goods from storage.
                if (row == null || row.ItemType != EItemType.Goods)
                {
                    continue;
                }
                if ((long)item.Amount <= 0)
                {
                    continue;
                }
                if (seen.Add(item.No.Value))
                {
                    sellableGoods.Add(item.No);
                }
            }
            sellableGoods.Sort((a, b) => a.Value.CompareTo(b.Value));

            // Drop a selection whose owned count fell to zero (e.g. after registering it all).
            if (selectedSellItem.HasValue && itemStore.GetItemAmount(selectedSellItem.Value) <= 0)
            {
                selectedSellItem = null;
            }
        }

        public void SelectSellItem(ItemNo no)
        {
            selectedSellItem = no;
            sellQty = 1;
            // Default price = the cached 시세 average (per unit) if any, else the floor.
            sellUnitPrice = DefaultUnitPriceFor(no);
            SellChanged?.Invoke();
            LoadSellSalePricesAsync(no).Forget();
        }

        public void SetSellUnitPrice(long price)
        {
            sellUnitPrice = price < 0 ? 0 : price;
            SellChanged?.Invoke();
        }

        public void SetSellQty(int qty)
        {
            long owned = SellOwned;
            int max = owned >= int.MaxValue ? int.MaxValue : (int)owned;
            if (max < 1)
            {
                max = 1;
            }
            sellQty = Math.Clamp(qty, 1, max);
            SellChanged?.Invoke();
        }

        public void StepSellQty(int delta) => SetSellQty(sellQty + delta);

        /// <summary>
        /// Ensure the per-unit 시세 stats for a product are cached (buy popup + sell panel).
        /// Returns the stats, or null on failure; an all-zero result means "no history".
        /// </summary>
        public async UniTask<AuctionQuerySalePrices> EnsureSalePricesAsync(ItemNo no)
        {
            if (salePricesCache.TryGetValue(no.Value, out AuctionQuerySalePrices cached))
            {
                return cached;
            }
            NetworkResponse<AuctionQuerySalePrices> resp =
                await auctionBackend.QuerySalePricesAsync(Category, no);
            AuctionQuerySalePrices data = resp.IsSuccess && resp.Data != null ? resp.Data : null;
            if (data != null)
            {
                salePricesCache[no.Value] = data;
            }
            return data;
        }

        public AuctionQuerySalePrices GetSalePrices(ItemNo no) =>
            salePricesCache.TryGetValue(no.Value, out AuctionQuerySalePrices sp) ? sp : null;

        private long DefaultUnitPriceFor(ItemNo no)
        {
            if (salePricesCache.TryGetValue(no.Value, out AuctionQuerySalePrices sp) &&
                sp != null && sp.Count > 0 && (long)sp.Avg > 0)
            {
                return (long)sp.Avg;
            }
            return AuctionPriceMin.Value;
        }

        private async UniTaskVoid LoadSellSalePricesAsync(ItemNo no)
        {
            AuctionQuerySalePrices data = await EnsureSalePricesAsync(no);
            // Ignore if the selection changed while the fetch was in flight.
            if (!selectedSellItem.HasValue || selectedSellItem.Value.Value != no.Value)
            {
                return;
            }
            // Adopt the avg as the default only if the user hasn't moved off the floor default.
            if (data != null && data.Count > 0 && (long)data.Avg > 0 &&
                sellUnitPrice == AuctionPriceMin.Value)
            {
                sellUnitPrice = (long)data.Avg;
            }
            SellChanged?.Invoke();
        }

        // ── Client guards (pure; return a ConstraintMessage key or null when allowed) ──

        /// <summary>
        /// Blocks a register the server would reject: total price out of bounds, quantity
        /// above owned, or the per-user listing cap reached. Returns null when allowed.
        /// </summary>
        public string GetRegisterBlockKey()
        {
            if (!selectedSellItem.HasValue)
            {
                return null;
            }
            long total = SellGross;
            if (total < AuctionPriceMin.Value || total > AuctionPriceMax.Value)
            {
                return "Loc_Auction_PriceOutOfRange";
            }
            if (sellQty > SellOwned)
            {
                return "Loc_Auction_QtyExceedsOwned";
            }
            if (ListingsBadgeCount >= AuctionMaxListingsPerUser.Value)
            {
                return "Loc_Auction_MaxListings";
            }
            return null;
        }

        /// <summary>
        /// Blocks buying one's own listing ONLY when this authority forbids self-buy
        /// (go server); the localbackend allows it. Never branches on BuildMode — the
        /// capability lives on the backend port. Returns null when allowed.
        /// </summary>
        public string GetBuyBlockKey(AuctionProduct product)
        {
            if (product == null)
            {
                return null;
            }
            if (!auctionBackend.AllowsSelfBuy && IsMine(product))
            {
                return "Loc_Auction_CannotBuyOwn";
            }
            return null;
        }

        // ── Mutations (each refreshes the affected slice on success; the View toasts) ──

        public async UniTask<bool> RegisterAsync()
        {
            if (!selectedSellItem.HasValue)
            {
                return false;
            }
            // RegisterAsync takes the TOTAL price; a stackable goods listing uses productNo +
            // count with itemId 0.
            long total = SellGross;
            NetworkResponse<AuctionRegister> resp = await auctionBackend.RegisterAsync(
                Category, selectedSellItem.Value, default, total, sellQty);
            if (!resp.IsSuccess)
            {
                return false;
            }
            selectedSellItem = null;
            RefreshSellInventory();
            SellChanged?.Invoke();
            await RefreshBoardAsync();
            return true;
        }

        public async UniTask<bool> BuyAsync(AuctionProductId id)
        {
            NetworkResponse<AuctionBuy> resp = await auctionBackend.BuyAsync(id);
            if (!resp.IsSuccess)
            {
                return false;
            }
            // This sale just became a new 시세 data point (the backend folds it at buy), so the
            // cached stats for the product are stale — drop them and let the next popup /
            // sell-panel lookup re-fetch.
            if (resp.Data?.Product != null)
            {
                salePricesCache.Remove(resp.Data.Product.ProductNo.Value);
            }
            // Remove the bought listing from the accumulated browse list (it is gone from the
            // marketplace) without a full re-fetch.
            int idx = browseRows.FindIndex(p => p.Id.Value == id.Value);
            if (idx >= 0)
            {
                browseRows.RemoveAt(idx);
                BrowseChanged?.Invoke(false);
            }
            return true;
        }

        public async UniTask<bool> CancelAsync(AuctionProductId id)
        {
            NetworkResponse<AuctionCancel> resp = await auctionBackend.CancelAsync(id);
            if (!resp.IsSuccess)
            {
                return false;
            }
            await RefreshBoardAsync();
            return true;
        }

        public async UniTask<bool> ReceiveProceedsAsync(List<AuctionProductId> ids)
        {
            if (ids == null || ids.Count == 0)
            {
                return false;
            }
            NetworkResponse<AuctionReceiveProceeds> resp =
                await auctionBackend.ReceiveProceedsAsync(ids);
            if (!resp.IsSuccess)
            {
                return false;
            }
            await RefreshBoardAsync();
            return true;
        }

        public UniTask<bool> ReceiveAllProceedsAsync()
        {
            var ids = new List<AuctionProductId>(soldRows.Count);
            foreach (AuctionProduct p in soldRows)
            {
                ids.Add(p.Id);
            }
            return ReceiveProceedsAsync(ids);
        }

        public async UniTask<bool> ReregisterAsync(AuctionProductId id, long newTotalPrice)
        {
            NetworkResponse<AuctionReregister> resp =
                await auctionBackend.ReregisterAsync(id, newTotalPrice);
            if (!resp.IsSuccess)
            {
                return false;
            }
            await RefreshBoardAsync();
            return true;
        }

        // ── Fee / price math (pure) ──

        /// <summary>Fee = ceil(total × permil / 1000). Integer-exact, matches the authority.</summary>
        public static long FeeOf(long total, int permil) => CeilDiv(total * permil, 1000);

        /// <summary>Per-unit price = ceil(totalPrice / count); the stored Price is the total.</summary>
        public static long PerUnit(long total, int count) => count <= 0 ? total : CeilDiv(total, count);

        private static long CeilDiv(long a, long b) => b <= 0 ? 0 : (a + b - 1) / b;

        private void OnItemsChanged()
        {
            RefreshSellInventory();
            SellChanged?.Invoke();
        }
    }
}
