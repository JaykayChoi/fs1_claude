using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core;
using FS1.Core.Assets;
using FS1.Core.Navigation;
using FS1.Core.Toast;
using FS1.Core.UI;
using FS1.Models.Application;
using FS1.Network;
using FS1.Network.L2C;
using FS1.ViewModels.Auction;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Auction
{
    /// <summary>
    /// Full-screen 거래소 (auction) HUD. A focused overlay (Mail pattern): the shared
    /// chrome supplies the gold pill + centered "거래소" title + close X, so this UXML
    /// carries NO title/close markup. Four sidebar sections — 구매(Buy) / 판매 등록(Sell) /
    /// 판매 물품(Listings) / 히스토리(History) — reproduce reference Exchange.dc.html for the
    /// goods category only.
    ///
    /// The buy browse list is a virtualized <see cref="ListView"/> (element reuse) with
    /// LastPage-driven infinite scroll; the smaller lists (sell inventory, listings,
    /// history) are imperative rows. The buy-confirm and reregister popups are INLINE
    /// absolute overlays inside this document (not PopupViewBase) — ESC closes the topmost
    /// inline overlay first, then the HUD.
    ///
    /// All state + guard math lives in <see cref="AuctionHudViewModel"/>; this View only
    /// queries elements, paints, and forwards clicks.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class AuctionHudView : HudViewBase
    {
        private const string LocTable = "CommonUI";
        private const string ConstraintTable = "ConstraintMessage";

        // Buy row virtualization: rows are ~92px, matching the design's list density.
        private const float BuyRowHeight = 108f;

        // Fetch the next page when the buy list is scrolled within this fraction of the bottom.
        private const float ScrollFetchThreshold = 0.9f;

        // Search debounce so a keystroke storm does not fire one server query per character.
        private const int SearchDebounceMs = 300;

        private AuctionHudViewModel viewModel;
        private IAuctionHudService auctionHudService;
        private IItemIconService iconService;
        private ICmsProvider cms;

        // ── Sidebar ──
        private Label sidebarTitle;
        private Button navBuy;
        private Button navSell;
        private Button navListings;
        private Button navHistory;
        private Label navListingsBadge;
        private Label feeListingLabel;
        private Label feeListingValue;
        private Label feeCommissionLabel;
        private Label feeCommissionValue;

        // ── Main header ──
        private Label sectionTitle;
        private Label tabGoods;
        private VisualElement searchBox;
        private TextField searchInput;
        private Label searchPlaceholder;

        // ── Section containers ──
        private VisualElement buySection;
        private VisualElement sellSection;
        private VisualElement listingsSection;
        private VisualElement historySection;

        // ── Buy section ──
        private Label buyColItem;
        private Label buyColQty;
        private Label buyColPrice;
        private ListView buyList;
        private ScrollView buyScrollView;
        private Label buyEmpty;

        // ── Sell section ──
        private Label sellInvTitle;
        private Label sellInvCount;
        private VisualElement sellInvGrid;
        private VisualElement sellEmpty;
        private Label sellEmptyText;
        private VisualElement sellPanel;
        private VisualElement sellSelIconSlot;
        private ItemIconView sellSelIcon;
        private VisualElement sellSelRarity;
        private Label sellSelName;
        private Label sellSelOwned;
        private Label sellPriceTitle;
        private Label sellLowLabel;
        private Label sellLow;
        private Label sellAvgLabel;
        private Label sellAvg;
        private Label sellHighLabel;
        private Label sellHigh;
        private Label sellPriceInputLabel;
        private TextField sellPriceInput;
        private Label sellQtyLabel;
        private Button sellQtyMinus;
        private Label sellQtyValue;
        private Button sellQtyPlus;
        private Label sellGrossLabel;
        private Label sellGross;
        private Label sellFeeLabel;
        private Label sellFee;
        private Label sellCommissionLabel;
        private Label sellCommission;
        private Label sellPayoutLabel;
        private Label sellPayout;
        private Button sellRegister;

        // ── Listings section ──
        private Button listingsReceiveAll;
        private Label listingsColItem;
        private Label listingsColQty;
        private Label listingsColPrice;
        private Label listingsColTime;
        private ScrollView listingsList;
        private Label listingsEmpty;

        // ── History section ──
        private Label historyColItem;
        private Label historyColQty;
        private Label historyColPrice;
        private Label historyColFee;
        private Label historyColPayout;
        private Label historyColDate;
        private ScrollView historyList;
        private Label historyEmpty;

        // ── Inline buy popup ──
        private VisualElement buyPopup;
        private Label bpTitle;
        private Button bpClose;
        private VisualElement bpIconSlot;
        private ItemIconView bpIcon;
        private VisualElement bpRarity;
        private Label bpName;
        private Label bpSeller;
        private Label bpLowLabel;
        private Label bpLow;
        private Label bpAvgLabel;
        private Label bpAvg;
        private Label bpHighLabel;
        private Label bpHigh;
        private Label bpCountLabel;
        private Label bpCount;
        private Label bpTotalLabel;
        private Label bpTotal;
        private Button bpCancel;
        private Button bpConfirm;

        // ── Inline reregister popup ──
        private VisualElement rrPopup;
        private Label rrTitle;
        private Button rrClose;
        private Label rrCurrentLabel;
        private Label rrCurrent;
        private Label rrInputLabel;
        private TextField rrInput;
        private Label rrFeeLabel;
        private Label rrFee;
        private Button rrCancel;
        private Button rrConfirm;

        // ── Runtime state ──
        private AuctionProduct currentBuyProduct;
        private AuctionProduct currentReregisterProduct;
        private bool buyPopupOpen;
        private bool rrPopupOpen;

        // Per-list icon-load cancellation so a rebuild never binds a stale texture to a
        // recycled element. The virtualized buy list uses a per-row userData compare instead.
        private CancellationTokenSource sellInvIconCts;
        private CancellationTokenSource sellPanelIconCts;
        private CancellationTokenSource listingsIconCts;
        private CancellationTokenSource historyIconCts;
        private CancellationTokenSource buyPopupIconCts;

        // Search debounce token — cancelled and replaced on each keystroke.
        private CancellationTokenSource searchDebounceCts;

        [Inject]
        public void Construct(
            AuctionHudViewModel viewModel,
            IAuctionHudService auctionHudService,
            IItemIconService iconService,
            ICmsProvider cms)
        {
            this.viewModel = viewModel;
            this.auctionHudService = auctionHudService;
            this.iconService = iconService;
            this.cms = cms;
        }

        protected override void Awake()
        {
            base.Awake();
            // Hide before the UIDocument's first paint to avoid a one-frame flash; the eager
            // Resolve in ProjectLifetimeScope.OnSceneLoaded guarantees Start has run before Open().
            root.style.display = DisplayStyle.None;
        }

        private void Start()
        {
            QueryElements();
            WireEvents();
            SetupBuyList();
            SetupScrolls();
            SubscribeViewModel();
            RefreshLocale();
        }

        private void OnDestroy()
        {
            UnsubscribeViewModel();
            CancelAllIconLoads();
            searchDebounceCts?.Cancel();
            searchDebounceCts?.Dispose();
        }

        // ───────────────────── HudViewBase hooks ─────────────────────

        protected override void OnEnterHud(object shortcut)
        {
            // Close any inline overlay left from a prior session so a fresh open is clean.
            CloseBuyPopup();
            CloseReregisterPopup();
            if (buyScrollView != null)
            {
                buyScrollView.scrollOffset = Vector2.zero;
            }
            viewModel.OpenAsync().Forget();
        }

        protected override object OnLeaveHud()
        {
            return null;
        }

        /// <summary>
        /// ESC / system back closes the topmost inline overlay first; with none open it
        /// closes the HUD via the service so IsActive stays in sync with the nav stack.
        /// </summary>
        public override bool OnBackRequested()
        {
            if (rrPopupOpen)
            {
                CloseReregisterPopup();
                return true;
            }
            if (buyPopupOpen)
            {
                CloseBuyPopup();
                return true;
            }
            auctionHudService.Close();
            return true;
        }

        protected override void OnLocaleChanged()
        {
            RefreshLocale();
            // Names are CMS-localized — repaint every visible list.
            RenderSection();
            RebuildSellInventory();
            RebuildListings();
            RebuildHistory();
            // Re-resolve the active name search against the new locale's names.
            if (viewModel.CurrentSection == AuctionSection.Buy)
            {
                viewModel.ReapplySearchAsync().Forget();
            }
        }

        // ───────────────────── Element query + wiring ─────────────────────

        private void QueryElements()
        {
            sidebarTitle = root.Q<Label>("auction-hud__sidebar-title");
            navBuy = root.Q<Button>("auction-hud__nav-buy");
            navSell = root.Q<Button>("auction-hud__nav-sell");
            navListings = root.Q<Button>("auction-hud__nav-listings");
            navHistory = root.Q<Button>("auction-hud__nav-history");
            navListingsBadge = root.Q<Label>("auction-hud__nav-listings-badge");
            feeListingLabel = root.Q<Label>("auction-hud__fee-listing-label");
            feeListingValue = root.Q<Label>("auction-hud__fee-listing-value");
            feeCommissionLabel = root.Q<Label>("auction-hud__fee-commission-label");
            feeCommissionValue = root.Q<Label>("auction-hud__fee-commission-value");

            sectionTitle = root.Q<Label>("auction-hud__section-title");
            tabGoods = root.Q<Label>("auction-hud__tab-goods");
            searchBox = root.Q<VisualElement>("auction-hud__search");
            searchInput = root.Q<TextField>("auction-hud__search-input");
            searchPlaceholder = root.Q<Label>("auction-hud__search-placeholder");

            buySection = root.Q<VisualElement>("auction-hud__buy-section");
            sellSection = root.Q<VisualElement>("auction-hud__sell-section");
            listingsSection = root.Q<VisualElement>("auction-hud__listings-section");
            historySection = root.Q<VisualElement>("auction-hud__history-section");

            buyColItem = root.Q<Label>("auction-hud__buy-col-item");
            buyColQty = root.Q<Label>("auction-hud__buy-col-qty");
            buyColPrice = root.Q<Label>("auction-hud__buy-col-price");
            buyList = root.Q<ListView>("auction-hud__buy-list");
            buyEmpty = root.Q<Label>("auction-hud__buy-empty");

            sellInvTitle = root.Q<Label>("auction-hud__sell-inv-title");
            sellInvCount = root.Q<Label>("auction-hud__sell-inv-count");
            sellInvGrid = root.Q<VisualElement>("auction-hud__sell-inv-grid");
            sellEmpty = root.Q<VisualElement>("auction-hud__sell-empty");
            sellEmptyText = root.Q<Label>("auction-hud__sell-empty-text");
            sellPanel = root.Q<VisualElement>("auction-hud__sell-panel");
            sellSelIconSlot = root.Q<VisualElement>("auction-hud__sell-sel-iconslot");
            sellSelRarity = root.Q<VisualElement>("auction-hud__sell-sel-rarity");
            sellSelName = root.Q<Label>("auction-hud__sell-sel-name");
            sellSelOwned = root.Q<Label>("auction-hud__sell-sel-owned");
            sellPriceTitle = root.Q<Label>("auction-hud__sell-price-title");
            sellLowLabel = root.Q<Label>("auction-hud__sell-low-label");
            sellLow = root.Q<Label>("auction-hud__sell-low");
            sellAvgLabel = root.Q<Label>("auction-hud__sell-avg-label");
            sellAvg = root.Q<Label>("auction-hud__sell-avg");
            sellHighLabel = root.Q<Label>("auction-hud__sell-high-label");
            sellHigh = root.Q<Label>("auction-hud__sell-high");
            sellPriceInputLabel = root.Q<Label>("auction-hud__sell-price-input-label");
            sellPriceInput = root.Q<TextField>("auction-hud__sell-price-input");
            sellQtyLabel = root.Q<Label>("auction-hud__sell-qty-label");
            sellQtyMinus = root.Q<Button>("auction-hud__sell-qty-minus");
            sellQtyValue = root.Q<Label>("auction-hud__sell-qty-value");
            sellQtyPlus = root.Q<Button>("auction-hud__sell-qty-plus");
            sellGrossLabel = root.Q<Label>("auction-hud__sell-gross-label");
            sellGross = root.Q<Label>("auction-hud__sell-gross");
            sellFeeLabel = root.Q<Label>("auction-hud__sell-fee-label");
            sellFee = root.Q<Label>("auction-hud__sell-fee");
            sellCommissionLabel = root.Q<Label>("auction-hud__sell-commission-label");
            sellCommission = root.Q<Label>("auction-hud__sell-commission");
            sellPayoutLabel = root.Q<Label>("auction-hud__sell-payout-label");
            sellPayout = root.Q<Label>("auction-hud__sell-payout");
            sellRegister = root.Q<Button>("auction-hud__sell-register");

            listingsReceiveAll = root.Q<Button>("auction-hud__listings-receive-all");
            listingsColItem = root.Q<Label>("auction-hud__listings-col-item");
            listingsColQty = root.Q<Label>("auction-hud__listings-col-qty");
            listingsColPrice = root.Q<Label>("auction-hud__listings-col-price");
            listingsColTime = root.Q<Label>("auction-hud__listings-col-time");
            listingsList = root.Q<ScrollView>("auction-hud__listings-list");
            listingsEmpty = root.Q<Label>("auction-hud__listings-empty");

            historyColItem = root.Q<Label>("auction-hud__history-col-item");
            historyColQty = root.Q<Label>("auction-hud__history-col-qty");
            historyColPrice = root.Q<Label>("auction-hud__history-col-price");
            historyColFee = root.Q<Label>("auction-hud__history-col-fee");
            historyColPayout = root.Q<Label>("auction-hud__history-col-payout");
            historyColDate = root.Q<Label>("auction-hud__history-col-date");
            historyList = root.Q<ScrollView>("auction-hud__history-list");
            historyEmpty = root.Q<Label>("auction-hud__history-empty");

            buyPopup = root.Q<VisualElement>("auction-hud__buy-popup");
            bpTitle = root.Q<Label>("auction-hud__bp-title");
            bpClose = root.Q<Button>("auction-hud__bp-close");
            bpIconSlot = root.Q<VisualElement>("auction-hud__bp-iconslot");
            bpRarity = root.Q<VisualElement>("auction-hud__bp-rarity");
            bpName = root.Q<Label>("auction-hud__bp-name");
            bpSeller = root.Q<Label>("auction-hud__bp-seller");
            bpLowLabel = root.Q<Label>("auction-hud__bp-low-label");
            bpLow = root.Q<Label>("auction-hud__bp-low");
            bpAvgLabel = root.Q<Label>("auction-hud__bp-avg-label");
            bpAvg = root.Q<Label>("auction-hud__bp-avg");
            bpHighLabel = root.Q<Label>("auction-hud__bp-high-label");
            bpHigh = root.Q<Label>("auction-hud__bp-high");
            bpCountLabel = root.Q<Label>("auction-hud__bp-count-label");
            bpCount = root.Q<Label>("auction-hud__bp-count");
            bpTotalLabel = root.Q<Label>("auction-hud__bp-total-label");
            bpTotal = root.Q<Label>("auction-hud__bp-total");
            bpCancel = root.Q<Button>("auction-hud__bp-cancel");
            bpConfirm = root.Q<Button>("auction-hud__bp-confirm");

            rrPopup = root.Q<VisualElement>("auction-hud__rr-popup");
            rrTitle = root.Q<Label>("auction-hud__rr-title");
            rrClose = root.Q<Button>("auction-hud__rr-close");
            rrCurrentLabel = root.Q<Label>("auction-hud__rr-current-label");
            rrCurrent = root.Q<Label>("auction-hud__rr-current");
            rrInputLabel = root.Q<Label>("auction-hud__rr-input-label");
            rrInput = root.Q<TextField>("auction-hud__rr-input");
            rrFeeLabel = root.Q<Label>("auction-hud__rr-fee-label");
            rrFee = root.Q<Label>("auction-hud__rr-fee");
            rrCancel = root.Q<Button>("auction-hud__rr-cancel");
            rrConfirm = root.Q<Button>("auction-hud__rr-confirm");

            // Persistent icons live in their slots for the View's lifetime; re-Bound per render.
            sellSelIcon = new ItemIconView();
            sellSelIcon.AddToClassList("item-icon--tile");
            sellSelIconSlot?.Add(sellSelIcon);

            bpIcon = new ItemIconView();
            bpIcon.AddToClassList("item-icon--tile");
            bpIconSlot?.Add(bpIcon);
        }

        private void WireEvents()
        {
            if (navBuy != null) navBuy.clicked += () => EnterSection(AuctionSection.Buy);
            if (navSell != null) navSell.clicked += () => EnterSection(AuctionSection.Sell);
            if (navListings != null) navListings.clicked += () => EnterSection(AuctionSection.Listings);
            if (navHistory != null) navHistory.clicked += () => EnterSection(AuctionSection.History);

            if (searchInput != null) searchInput.RegisterValueChangedCallback(OnSearchChanged);

            if (sellPriceInput != null) sellPriceInput.RegisterValueChangedCallback(OnSellPriceChanged);
            if (sellQtyMinus != null) sellQtyMinus.clicked += () => viewModel.StepSellQty(-1);
            if (sellQtyPlus != null) sellQtyPlus.clicked += () => viewModel.StepSellQty(1);
            if (sellRegister != null) sellRegister.clicked += OnRegisterClicked;

            if (listingsReceiveAll != null) listingsReceiveAll.clicked += OnReceiveAllClicked;

            if (bpClose != null) bpClose.clicked += CloseBuyPopup;
            if (bpCancel != null) bpCancel.clicked += CloseBuyPopup;
            if (bpConfirm != null) bpConfirm.clicked += OnBuyConfirmClicked;
            // Backdrop click (on the overlay itself, not the modal panel) closes.
            if (buyPopup != null)
            {
                buyPopup.RegisterCallback<ClickEvent>(evt =>
                {
                    if (evt.target == buyPopup) CloseBuyPopup();
                });
            }

            if (rrClose != null) rrClose.clicked += CloseReregisterPopup;
            if (rrCancel != null) rrCancel.clicked += CloseReregisterPopup;
            if (rrConfirm != null) rrConfirm.clicked += OnReregisterConfirmClicked;
            if (rrInput != null) rrInput.RegisterValueChangedCallback(OnReregisterPriceChanged);
            if (rrPopup != null)
            {
                rrPopup.RegisterCallback<ClickEvent>(evt =>
                {
                    if (evt.target == rrPopup) CloseReregisterPopup();
                });
            }
        }

        private void SubscribeViewModel()
        {
            viewModel.SectionChanged += OnSectionChanged;
            viewModel.BrowseChanged += OnBrowseChanged;
            viewModel.BoardChanged += OnBoardChanged;
            viewModel.SellChanged += OnSellChanged;
        }

        private void UnsubscribeViewModel()
        {
            if (viewModel == null)
            {
                return;
            }
            viewModel.SectionChanged -= OnSectionChanged;
            viewModel.BrowseChanged -= OnBrowseChanged;
            viewModel.BoardChanged -= OnBoardChanged;
            viewModel.SellChanged -= OnSellChanged;
        }

        // ───────────────────── Localized static text ─────────────────────

        private void RefreshLocale()
        {
            SetText(sidebarTitle, L("Loc_Auction_SidebarMenu", "거래 메뉴"));

            SetNavText(navBuy, "Loc_Auction_Nav_Buy", "구매");
            SetNavText(navSell, "Loc_Auction_Nav_Sell", "판매 등록");
            SetNavText(navListings, "Loc_Auction_Nav_Listings", "판매 물품");
            SetNavText(navHistory, "Loc_Auction_Nav_History", "히스토리");

            // Fees from the real consts (permil → percent), NOT the design's flat 15%.
            SetText(feeListingLabel, L("Loc_Auction_FeeListing", "등록 수수료"));
            SetText(feeListingValue, PercentOf(AuctionListingFeePermil.Value));
            SetText(feeCommissionLabel, L("Loc_Auction_FeeCommission", "판매 수수료"));
            SetText(feeCommissionValue, PercentOf(AuctionSaleCommissionPermil.Value));

            SetText(tabGoods, L("Loc_Auction_Tab_Goods", "상품"));
            SetText(searchPlaceholder, L("Loc_Auction_Search_Placeholder", "물품 이름으로 검색…"));

            SetText(buyColItem, L("Loc_Auction_Col_ItemSeller", "물품 / 판매자"));
            SetText(buyColQty, L("Loc_Auction_Col_Qty", "수량"));
            SetText(buyColPrice, L("Loc_Auction_Col_UnitPrice", "가격 (개당)"));
            SetText(buyEmpty, L("Loc_Auction_Buy_Empty", "검색 결과가 없습니다."));

            SetText(sellInvTitle, L("Loc_Auction_Sell_InvTitle", "내 인벤토리"));
            SetText(sellEmptyText, L("Loc_Auction_Sell_Empty", "인벤토리에서 판매할 아이템을 선택하세요."));
            SetText(sellPriceTitle, L("Loc_Auction_Price_Recent", "최근 시세"));
            SetText(sellLowLabel, L("Loc_Auction_Price_Low", "최저"));
            SetText(sellAvgLabel, L("Loc_Auction_Price_Avg", "평균"));
            SetText(sellHighLabel, L("Loc_Auction_Price_High", "최고"));
            SetText(sellPriceInputLabel, L("Loc_Auction_Sell_UnitPriceLabel", "개당 판매가"));
            SetText(sellQtyLabel, L("Loc_Auction_Sell_QtyLabel", "판매 수량"));
            SetText(sellGrossLabel, L("Loc_Auction_Sell_Gross", "판매 총액"));
            SetText(sellFeeLabel, L("Loc_Auction_Sell_ListingFee", "등록 수수료 (즉시 차감)"));
            SetText(sellCommissionLabel, L("Loc_Auction_Sell_Commission", "판매 수수료 (정산 시)"));
            SetText(sellPayoutLabel, L("Loc_Auction_Sell_Payout", "정산 예정액"));
            SetText(sellRegister, L("Loc_Auction_Sell_Register", "거래소에 판매 등록"));

            SetText(listingsReceiveAll, L("Loc_Auction_Listings_ReceiveAll", "모두 수령"));
            SetText(listingsColItem, L("Loc_Auction_Listings_ColItem", "물품"));
            SetText(listingsColQty, L("Loc_Auction_Listings_ColQty", "수량"));
            SetText(listingsColPrice, L("Loc_Auction_Listings_ColPrice", "등록가 (개당)"));
            SetText(listingsColTime, L("Loc_Auction_Listings_ColTime", "남은 시간"));
            SetText(listingsEmpty, L("Loc_Auction_Listings_Empty", "등록한 물품이 없습니다."));

            SetText(historyColItem, L("Loc_Auction_History_ColItem", "물품"));
            SetText(historyColQty, L("Loc_Auction_History_ColQty", "수량"));
            SetText(historyColPrice, L("Loc_Auction_History_ColPrice", "판매가"));
            SetText(historyColFee, L("Loc_Auction_History_ColFee", "수수료"));
            SetText(historyColPayout, L("Loc_Auction_History_ColPayout", "정산액"));
            SetText(historyColDate, L("Loc_Auction_History_ColDate", "판매 일시"));
            SetText(historyEmpty, L("Loc_Auction_History_Empty", "판매 내역이 없습니다."));

            SetText(bpTitle, L("Loc_Auction_BuyPopup_Title", "물품 구매"));
            SetText(bpLowLabel, L("Loc_Auction_Price_Low", "최저"));
            SetText(bpAvgLabel, L("Loc_Auction_Price_Avg", "평균"));
            SetText(bpHighLabel, L("Loc_Auction_Price_High", "최고"));
            SetText(bpCountLabel, L("Loc_Auction_BuyPopup_Count", "구매 수량"));
            SetText(bpTotalLabel, L("Loc_Auction_BuyPopup_Total", "총 결제액"));
            SetText(bpCancel, L("Loc_Auction_BuyPopup_Cancel", "취소"));
            SetText(bpConfirm, L("Loc_Auction_BuyPopup_Confirm", "구매하기"));

            SetText(rrTitle, L("Loc_Auction_Reregister_Title", "재등록"));
            SetText(rrCurrentLabel, L("Loc_Auction_Reregister_CurrentPrice", "현재 등록가 (개당)"));
            SetText(rrInputLabel, L("Loc_Auction_Reregister_NewPrice", "새 개당 판매가"));
            SetText(rrFeeLabel, L("Loc_Auction_Reregister_Fee", "등록 수수료"));
            SetText(rrCancel, L("Loc_Auction_Reregister_Cancel", "취소"));
            SetText(rrConfirm, L("Loc_Auction_Reregister_Confirm", "재등록"));
        }

        // ───────────────────── Section switching ─────────────────────

        private void EnterSection(AuctionSection section)
        {
            viewModel.EnterSectionAsync(section).Forget();
        }

        private void OnSectionChanged()
        {
            // Sync the search box to the VM's query (a section swap may reset it).
            if (searchInput != null)
            {
                searchInput.SetValueWithoutNotify(viewModel.SearchQuery);
                UpdateSearchPlaceholder();
            }
            RenderSection();
        }

        // Toggle which section container is visible + the active nav + the section title
        // + the search box (구매 only), then paint the active section's content.
        private void RenderSection()
        {
            AuctionSection s = viewModel.CurrentSection;

            SetHidden(buySection, s != AuctionSection.Buy);
            SetHidden(sellSection, s != AuctionSection.Sell);
            SetHidden(listingsSection, s != AuctionSection.Listings);
            SetHidden(historySection, s != AuctionSection.History);

            navBuy?.EnableInClassList("auction-hud__nav--active", s == AuctionSection.Buy);
            navSell?.EnableInClassList("auction-hud__nav--active", s == AuctionSection.Sell);
            navListings?.EnableInClassList("auction-hud__nav--active", s == AuctionSection.Listings);
            navHistory?.EnableInClassList("auction-hud__nav--active", s == AuctionSection.History);

            SetHidden(searchBox, s != AuctionSection.Buy);
            SetText(sectionTitle, SectionTitleOf(s));

            switch (s)
            {
                case AuctionSection.Buy:
                    RefreshBuyList(reset: true);
                    break;
                case AuctionSection.Sell:
                    RebuildSellInventory();
                    RenderSellPanel();
                    break;
                case AuctionSection.Listings:
                    RebuildListings();
                    break;
                case AuctionSection.History:
                    RebuildHistory();
                    break;
                default:
                    break;
            }
        }

        private string SectionTitleOf(AuctionSection s)
        {
            switch (s)
            {
                case AuctionSection.Buy: return L("Loc_Auction_Nav_Buy", "구매");
                case AuctionSection.Sell: return L("Loc_Auction_Nav_Sell", "판매 등록");
                case AuctionSection.Listings: return L("Loc_Auction_Nav_Listings", "판매 물품");
                case AuctionSection.History: return L("Loc_Auction_Nav_History", "히스토리");
                default: return string.Empty;
            }
        }

        // ───────────────────── Buy list (virtualized) ─────────────────────

        private void SetupBuyList()
        {
            if (buyList == null)
            {
                return;
            }
            buyList.makeItem = MakeBuyRow;
            buyList.bindItem = BindBuyRow;
            buyList.fixedItemHeight = BuyRowHeight;
            buyList.selectionType = SelectionType.None;
            buyList.itemsSource = viewModel.BrowseItemsSource;

            // The ListView builds its internal ScrollView in its constructor, so Q finds it now.
            buyScrollView = buyList.Q<ScrollView>();
            if (buyScrollView != null)
            {
                buyScrollView.verticalScrollerVisibility = ScrollerVisibility.Hidden;
                ScrollViewDragScroll.Enable(buyScrollView, ScrollAxis.Vertical);
                // Infinite scroll: fetch the next page when scrolled near the bottom.
                buyScrollView.verticalScroller.valueChanged += OnBuyScroll;
            }
        }

        // Mouse drag-to-scroll on the imperative lists (the buy ListView is handled in
        // SetupBuyList). Every project ScrollView needs this (UI_TOOLKIT.md §3).
        private void SetupScrolls()
        {
            EnableDragScroll(root.Q<ScrollView>("auction-hud__sell-inv-scroll"));
            EnableDragScroll(root.Q<ScrollView>("auction-hud__sell-panel"));
            EnableDragScroll(listingsList);
            EnableDragScroll(historyList);
        }

        private static void EnableDragScroll(ScrollView sv)
        {
            if (sv == null)
            {
                return;
            }
            sv.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            ScrollViewDragScroll.Enable(sv, ScrollAxis.Vertical);
        }

        private VisualElement MakeBuyRow()
        {
            var row = new VisualElement();
            row.AddToClassList("auction-hud__buy-row");

            var icon = new ItemIconView();
            icon.AddToClassList("item-icon--tile");
            icon.AddToClassList("auction-hud__buy-row-icon");
            row.Add(icon);

            var nameCol = new VisualElement();
            nameCol.AddToClassList("auction-hud__buy-row-namecol");

            var nameLine = new VisualElement();
            nameLine.AddToClassList("auction-hud__buy-row-nameline");
            var name = new Label();
            name.AddToClassList("auction-hud__buy-row-name");
            name.name = "row-name";
            nameLine.Add(name);
            var mine = new Label();
            mine.AddToClassList("auction-hud__buy-row-mine");
            mine.name = "row-mine";
            nameLine.Add(mine);
            nameCol.Add(nameLine);

            var seller = new Label();
            seller.AddToClassList("auction-hud__buy-row-seller");
            seller.name = "row-seller";
            nameCol.Add(seller);
            row.Add(nameCol);

            var qty = new Label();
            qty.AddToClassList("auction-hud__buy-row-qty");
            qty.name = "row-qty";
            row.Add(qty);

            var price = new Label();
            price.AddToClassList("auction-hud__buy-row-price");
            price.name = "row-price";
            row.Add(price);

            // Row click opens the inline buy popup for the CURRENTLY bound product (read from
            // userData, refreshed each bind) — a recycled row therefore always targets the
            // product it now shows. A drag-scroll captures the pointer so no click fires.
            row.RegisterCallback<ClickEvent>(evt =>
            {
                if (row.userData is AuctionProduct p)
                {
                    OpenBuyPopup(p);
                }
            });

            return row;
        }

        private void BindBuyRow(VisualElement element, int index)
        {
            IReadOnlyList<AuctionProduct> rows = viewModel.BrowseRows;
            if (index < 0 || index >= rows.Count)
            {
                return;
            }
            AuctionProduct product = rows[index];
            element.userData = product;

            CmsItemRow itemRow = cms.GetItem(product.ProductNo);
            var name = element.Q<Label>("row-name");
            var mine = element.Q<Label>("row-mine");
            var seller = element.Q<Label>("row-seller");
            var qty = element.Q<Label>("row-qty");
            var price = element.Q<Label>("row-price");

            name.text = itemRow != null ? itemRow.Name : string.Empty;

            bool isMine = viewModel.IsMine(product);
            SetHidden(mine, !isMine);
            if (isMine)
            {
                mine.text = L("Loc_Auction_Badge_Mine", "내 매물");
            }

            seller.text = product.SellerName ?? string.Empty;
            qty.text = NumberFormatter.FormatThousands(product.Count);
            price.text = NumberFormatter.FormatThousands(
                AuctionHudViewModel.PerUnit(product.Price, product.Count));

            var icon = element.Q<ItemIconView>();
            EItemGrade grade = itemRow != null ? itemRow.ItemGrade : EItemGrade.Common;
            icon.Bind(null, grade, 0, 0, showQuantity: false);
            if (itemRow != null && !string.IsNullOrEmpty(itemRow.Image))
            {
                // Stale guard: after the async load, apply only if the row still shows this
                // product (userData unchanged) — recycled rows rebind to a different product.
                LoadBuyRowIconAsync(element, icon, itemRow.Image, grade, product.Id).Forget();
            }
        }

        private async UniTaskVoid LoadBuyRowIconAsync(
            VisualElement row, ItemIconView icon, string address, EItemGrade grade, AuctionProductId id)
        {
            try
            {
                Texture2D tex = await iconService.LoadIconAsync(address, this.GetCancellationTokenOnDestroy());
                if (tex == null || !(row.userData is AuctionProduct p) || p.Id.Value != id.Value)
                {
                    return;
                }
                icon.Bind(tex, grade, 0, 0, showQuantity: false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        // Reset=true rebuilds (search / section change / open) and scrolls to top; reset=false
        // (append / row removed) refreshes visible bindings and re-checks the fill state.
        private void OnBrowseChanged(bool reset)
        {
            RefreshBuyList(reset);
        }

        private void RefreshBuyList(bool reset)
        {
            if (buyList == null)
            {
                return;
            }
            if (reset)
            {
                buyList.Rebuild();
                if (buyScrollView != null)
                {
                    buyScrollView.scrollOffset = Vector2.zero;
                }
            }
            else
            {
                buyList.RefreshItems();
            }
            UpdateBuyEmptyState();
            // A short first page must still trigger the next fetch: re-check fill after layout.
            buyList.schedule.Execute(TryAutoFill).StartingIn(60);
        }

        private void UpdateBuyEmptyState()
        {
            bool showEmpty = !viewModel.IsBrowseLoading && viewModel.BrowseRows.Count == 0;
            SetHidden(buyEmpty, !showEmpty);
            SetHidden(buyList, showEmpty);
        }

        private void OnBuyScroll(float value)
        {
            if (buyScrollView == null || !viewModel.CanFetchMore)
            {
                return;
            }
            Scroller s = buyScrollView.verticalScroller;
            if (s.highValue > 1f && value >= s.highValue * ScrollFetchThreshold)
            {
                viewModel.FetchNextPageAsync().Forget();
            }
        }

        // When the loaded rows do not fill the viewport there is no scroll to trigger the next
        // fetch, so pull another page until the viewport fills or the last page is reached.
        private void TryAutoFill()
        {
            if (buyScrollView == null || !viewModel.CanFetchMore || viewModel.BrowseRows.Count == 0)
            {
                return;
            }
            float content = buyScrollView.contentContainer.layout.height;
            float viewport = buyScrollView.contentViewport.layout.height;
            if (content <= viewport + 1f)
            {
                viewModel.FetchNextPageAsync().Forget();
            }
        }

        // ───────────────────── Search ─────────────────────

        private void OnSearchChanged(ChangeEvent<string> evt)
        {
            UpdateSearchPlaceholder();
            searchDebounceCts?.Cancel();
            searchDebounceCts?.Dispose();
            searchDebounceCts = new CancellationTokenSource();
            DebounceSearchAsync(evt.newValue, searchDebounceCts.Token).Forget();
        }

        private async UniTaskVoid DebounceSearchAsync(string query, CancellationToken ct)
        {
            try
            {
                await UniTask.Delay(SearchDebounceMs, cancellationToken: ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            await viewModel.ApplySearchAsync(query);
        }

        private void UpdateSearchPlaceholder()
        {
            if (searchPlaceholder == null || searchInput == null)
            {
                return;
            }
            SetHidden(searchPlaceholder, !string.IsNullOrEmpty(searchInput.value));
        }

        // ───────────────────── Sell section ─────────────────────

        private void OnSellChanged()
        {
            if (viewModel.CurrentSection != AuctionSection.Sell)
            {
                return;
            }
            RebuildSellInventory();
            RenderSellPanel();
        }

        private void RebuildSellInventory()
        {
            if (sellInvGrid == null)
            {
                return;
            }
            ReplaceCts(ref sellInvIconCts);
            CancellationToken ct = sellInvIconCts.Token;

            sellInvGrid.Clear();
            IReadOnlyList<ItemNo> goods = viewModel.SellableGoods;

            SetText(sellInvCount, string.Format(
                L("Loc_Auction_Sell_InvCount", "{0}종"), goods.Count));

            foreach (ItemNo no in goods)
            {
                CmsItemRow itemRow = cms.GetItem(no);
                if (itemRow == null)
                {
                    continue;
                }

                var cell = new VisualElement();
                cell.AddToClassList("auction-hud__sell-cell");
                if (viewModel.SelectedSellItem.HasValue &&
                    viewModel.SelectedSellItem.Value.Value == no.Value)
                {
                    cell.AddToClassList("auction-hud__sell-cell--selected");
                }

                var icon = new ItemIconView();
                icon.AddToClassList("item-icon--tile");
                icon.AddToClassList("auction-hud__sell-cell-icon");
                long owned = viewModel.OwnedOf(no);
                icon.Bind(null, itemRow.ItemGrade, owned, 0, showQuantity: true, compact: true);
                cell.Add(icon);

                var name = new Label(itemRow.Name);
                name.AddToClassList("auction-hud__sell-cell-name");
                cell.Add(name);

                ItemNo captured = no;
                cell.RegisterCallback<ClickEvent>(_ => viewModel.SelectSellItem(captured));

                sellInvGrid.Add(cell);

                if (!string.IsNullOrEmpty(itemRow.Image))
                {
                    LoadIconAsync(icon, itemRow.Image, itemRow.ItemGrade, owned, true, ct).Forget();
                }
            }
        }

        private void RenderSellPanel()
        {
            bool hasSel = viewModel.HasSellSelection;
            SetHidden(sellEmpty, hasSel);
            SetHidden(sellPanel, !hasSel);
            if (!hasSel)
            {
                return;
            }

            ItemNo no = viewModel.SelectedSellItem.Value;
            CmsItemRow itemRow = cms.GetItem(no);

            SetText(sellSelName, itemRow != null ? itemRow.Name : string.Empty);
            SetRarity(sellSelRarity, itemRow != null ? itemRow.ItemGrade : EItemGrade.Common);
            SetText(sellSelOwned, string.Format(
                L("Loc_Auction_Sell_Owned", "보유 수량 {0}개"),
                NumberFormatter.FormatThousands(viewModel.SellOwned)));

            RenderSalePrices(no, sellLow, sellAvg, sellHigh);

            // Reflect the VM price into the field ONLY when they disagree (a programmatic
            // change: new selection or the 시세 default). While the user types, the field
            // already parses to the VM price, so this skips the overwrite and never fights
            // the caret. SetValueWithoutNotify avoids re-triggering OnSellPriceChanged.
            if (sellPriceInput != null)
            {
                bool inSync = long.TryParse(sellPriceInput.value, out long shown)
                    && shown == viewModel.SellUnitPrice;
                if (!inSync)
                {
                    sellPriceInput.SetValueWithoutNotify(viewModel.SellUnitPrice.ToString());
                }
            }
            SetText(sellQtyValue, viewModel.SellQty.ToString());

            SetText(sellGross, NumberFormatter.FormatThousands(viewModel.SellGross));
            SetText(sellFee, "− " + NumberFormatter.FormatThousands(viewModel.SellListingFee));
            SetText(sellCommission, "− " + NumberFormatter.FormatThousands(viewModel.SellCommission));
            SetText(sellPayout, NumberFormatter.FormatThousands(viewModel.SellPayout));

            if (sellSelIcon != null && itemRow != null)
            {
                sellSelIcon.Bind(null, itemRow.ItemGrade, 0, 0, showQuantity: false);
                if (!string.IsNullOrEmpty(itemRow.Image))
                {
                    ReplaceCts(ref sellPanelIconCts);
                    LoadIconAsync(sellSelIcon, itemRow.Image, itemRow.ItemGrade, 0, false,
                        sellPanelIconCts.Token).Forget();
                }
            }
        }

        private void OnSellPriceChanged(ChangeEvent<string> evt)
        {
            if (long.TryParse(evt.newValue, out long price))
            {
                viewModel.SetSellUnitPrice(price);
            }
            else if (string.IsNullOrEmpty(evt.newValue))
            {
                viewModel.SetSellUnitPrice(0);
            }
        }

        private void OnRegisterClicked()
        {
            string blockKey = viewModel.GetRegisterBlockKey();
            if (blockKey != null)
            {
                ToastConstraint(blockKey);
                return;
            }
            RegisterAsync().Forget();
        }

        private async UniTaskVoid RegisterAsync()
        {
            bool ok = await viewModel.RegisterAsync();
            if (ok)
            {
                ToastMsg.Show(L("Loc_Auction_Toast_Registered", "거래소에 판매 등록했습니다"));
            }
        }

        // ───────────────────── Listings section ─────────────────────

        private void OnBoardChanged()
        {
            // Board data drives the sidebar badge always, plus the listings/history lists.
            UpdateListingsBadge();
            if (viewModel.CurrentSection == AuctionSection.Listings)
            {
                RebuildListings();
            }
            else if (viewModel.CurrentSection == AuctionSection.History)
            {
                RebuildHistory();
            }
            // The register cap guard reads the badge count, so keep the sell panel in sync too.
            if (viewModel.CurrentSection == AuctionSection.Sell)
            {
                RenderSellPanel();
            }
        }

        private void UpdateListingsBadge()
        {
            if (navListingsBadge == null)
            {
                return;
            }
            int count = viewModel.ListingsBadgeCount;
            SetHidden(navListingsBadge, count <= 0);
            navListingsBadge.text = count.ToString();
        }

        private void RebuildListings()
        {
            if (listingsList == null)
            {
                return;
            }
            ReplaceCts(ref listingsIconCts);
            CancellationToken ct = listingsIconCts.Token;

            listingsList.Clear();
            IReadOnlyList<AuctionProduct> listed = viewModel.ListedRows;
            IReadOnlyList<AuctionProduct> sold = viewModel.SoldRows;

            SetHidden(listingsReceiveAll, !viewModel.HasSoldRows);
            bool empty = listed.Count == 0 && sold.Count == 0;
            SetHidden(listingsEmpty, !empty);

            long now = NowUnixSec();
            foreach (AuctionProduct p in listed)
            {
                listingsList.Add(BuildListedRow(p, now, ct));
            }
            foreach (AuctionProduct p in sold)
            {
                listingsList.Add(BuildSoldRow(p, ct));
            }
        }

        private VisualElement BuildListedRow(AuctionProduct product, long now, CancellationToken ct)
        {
            var row = new VisualElement();
            row.AddToClassList("auction-hud__listings-row");

            AddRowIcon(row, product, "auction-hud__listings-row-icon", ct);

            var nameCol = new VisualElement();
            nameCol.AddToClassList("auction-hud__listings-row-namecol");
            CmsItemRow itemRow = cms.GetItem(product.ProductNo);
            var name = new Label(itemRow != null ? itemRow.Name : string.Empty);
            name.AddToClassList("auction-hud__listings-row-name");
            nameCol.Add(name);
            row.Add(nameCol);

            var qty = new Label(NumberFormatter.FormatThousands(product.Count));
            qty.AddToClassList("auction-hud__listings-row-qty");
            row.Add(qty);

            var price = new Label(NumberFormatter.FormatThousands(
                AuctionHudViewModel.PerUnit(product.Price, product.Count)));
            price.AddToClassList("auction-hud__listings-row-price");
            row.Add(price);

            long secondsLeft = (long)product.ExpirationTimeUnixSec - now;
            var time = new Label();
            time.AddToClassList("auction-hud__listings-row-time");
            bool expired = secondsLeft <= 0;
            if (expired)
            {
                time.text = L("Loc_Auction_Listings_Expired", "만료");
                time.AddToClassList("auction-hud__listings-row-time--expired");
            }
            else
            {
                time.text = FormatTimeLeft(secondsLeft);
                if (secondsLeft < 3600)
                {
                    time.AddToClassList("auction-hud__listings-row-time--urgent");
                }
            }
            row.Add(time);

            var actions = new VisualElement();
            actions.AddToClassList("auction-hud__listings-row-actions");
            if (expired)
            {
                var reregister = new Button { text = L("Loc_Auction_Listings_Reregister", "재등록") };
                reregister.AddToClassList("auction-hud__listings-reregister");
                AuctionProduct captured = product;
                reregister.clicked += () => OpenReregisterPopup(captured);
                actions.Add(reregister);
            }
            var cancel = new Button { text = L("Loc_Auction_Listings_Cancel", "등록 취소") };
            cancel.AddToClassList("auction-hud__listings-cancel");
            AuctionProductId cancelId = product.Id;
            cancel.clicked += () => CancelListingAsync(cancelId).Forget();
            actions.Add(cancel);
            row.Add(actions);

            return row;
        }

        private VisualElement BuildSoldRow(AuctionProduct product, CancellationToken ct)
        {
            var row = new VisualElement();
            row.AddToClassList("auction-hud__listings-row");

            AddRowIcon(row, product, "auction-hud__listings-row-icon", ct);

            var nameCol = new VisualElement();
            nameCol.AddToClassList("auction-hud__listings-row-namecol");
            CmsItemRow itemRow = cms.GetItem(product.ProductNo);
            var name = new Label(itemRow != null ? itemRow.Name : string.Empty);
            name.AddToClassList("auction-hud__listings-row-name");
            nameCol.Add(name);
            row.Add(nameCol);

            var qty = new Label(NumberFormatter.FormatThousands(product.Count));
            qty.AddToClassList("auction-hud__listings-row-qty");
            row.Add(qty);

            var price = new Label(NumberFormatter.FormatThousands(
                AuctionHudViewModel.PerUnit(product.Price, product.Count)));
            price.AddToClassList("auction-hud__listings-row-price");
            row.Add(price);

            var status = new Label(L("Loc_Auction_Listings_SoldTag", "판매됨"));
            status.AddToClassList("auction-hud__listings-row-time");
            status.AddToClassList("auction-hud__listings-row-time--sold");
            row.Add(status);

            var actions = new VisualElement();
            actions.AddToClassList("auction-hud__listings-row-actions");
            var receive = new Button { text = L("Loc_Auction_Listings_Receive", "정산 수령") };
            receive.AddToClassList("auction-hud__listings-receive");
            AuctionProductId id = product.Id;
            receive.clicked += () => ReceiveProceedsAsync(new List<AuctionProductId> { id }).Forget();
            actions.Add(receive);
            row.Add(actions);

            return row;
        }

        private void OnReceiveAllClicked()
        {
            ReceiveAllProceedsAsync().Forget();
        }

        private async UniTaskVoid ReceiveProceedsAsync(List<AuctionProductId> ids)
        {
            bool ok = await viewModel.ReceiveProceedsAsync(ids);
            if (ok)
            {
                ToastMsg.Show(L("Loc_Auction_Toast_ProceedsReceived", "정산 대금을 수령했습니다"));
            }
        }

        private async UniTaskVoid ReceiveAllProceedsAsync()
        {
            bool ok = await viewModel.ReceiveAllProceedsAsync();
            if (ok)
            {
                ToastMsg.Show(L("Loc_Auction_Toast_ProceedsReceived", "정산 대금을 수령했습니다"));
            }
        }

        private async UniTaskVoid CancelListingAsync(AuctionProductId id)
        {
            bool ok = await viewModel.CancelAsync(id);
            if (ok)
            {
                ToastMsg.Show(L("Loc_Auction_Toast_Cancelled", "등록을 취소했습니다. 물품은 우편으로 반환됩니다"));
            }
        }

        // ───────────────────── History section ─────────────────────

        private void RebuildHistory()
        {
            if (historyList == null)
            {
                return;
            }
            ReplaceCts(ref historyIconCts);
            CancellationToken ct = historyIconCts.Token;

            historyList.Clear();
            IReadOnlyList<AuctionProduct> done = viewModel.DoneRows;
            SetHidden(historyEmpty, done.Count != 0);

            foreach (AuctionProduct p in done)
            {
                historyList.Add(BuildHistoryRow(p, ct));
            }
        }

        private VisualElement BuildHistoryRow(AuctionProduct product, CancellationToken ct)
        {
            var row = new VisualElement();
            row.AddToClassList("auction-hud__history-row");

            AddRowIcon(row, product, "auction-hud__history-row-icon", ct);

            CmsItemRow itemRow = cms.GetItem(product.ProductNo);
            var name = new Label(itemRow != null ? itemRow.Name : string.Empty);
            name.AddToClassList("auction-hud__history-row-name");
            row.Add(name);

            var qty = new Label(NumberFormatter.FormatThousands(product.Count));
            qty.AddToClassList("auction-hud__history-row-qty");
            row.Add(qty);

            long total = product.Price;
            long commission = AuctionHudViewModel.FeeOf(total, AuctionSaleCommissionPermil.Value);

            var price = new Label(NumberFormatter.FormatThousands(total));
            price.AddToClassList("auction-hud__history-row-price");
            row.Add(price);

            var fee = new Label("− " + NumberFormatter.FormatThousands(commission));
            fee.AddToClassList("auction-hud__history-row-fee");
            row.Add(fee);

            var payout = new Label(NumberFormatter.FormatThousands(total - commission));
            payout.AddToClassList("auction-hud__history-row-payout");
            row.Add(payout);

            var date = new Label(FormatDate((long)product.TransactionTimeUnixSec));
            date.AddToClassList("auction-hud__history-row-date");
            row.Add(date);

            return row;
        }

        // ───────────────────── Inline buy popup ─────────────────────

        private void OpenBuyPopup(AuctionProduct product)
        {
            currentBuyProduct = product;
            CmsItemRow itemRow = cms.GetItem(product.ProductNo);

            SetText(bpName, itemRow != null ? itemRow.Name : string.Empty);
            SetRarity(bpRarity, itemRow != null ? itemRow.ItemGrade : EItemGrade.Common);
            SetText(bpSeller, string.Format(
                L("Loc_Auction_BuyPopup_Seller", "판매자 · {0}"), product.SellerName ?? string.Empty));
            SetText(bpCount, NumberFormatter.FormatThousands(product.Count));
            SetText(bpTotal, NumberFormatter.FormatThousands(product.Price));

            // 시세 numbers arrive async; show em-dashes until then.
            SetText(bpLow, "—");
            SetText(bpAvg, "—");
            SetText(bpHigh, "—");
            LoadBuyPopupSalePricesAsync(product.ProductNo).Forget();

            if (bpIcon != null && itemRow != null)
            {
                bpIcon.Bind(null, itemRow.ItemGrade, 0, 0, showQuantity: false);
                if (!string.IsNullOrEmpty(itemRow.Image))
                {
                    ReplaceCts(ref buyPopupIconCts);
                    LoadIconAsync(bpIcon, itemRow.Image, itemRow.ItemGrade, 0, false,
                        buyPopupIconCts.Token).Forget();
                }
            }

            buyPopupOpen = true;
            SetHidden(buyPopup, false);
        }

        private async UniTaskVoid LoadBuyPopupSalePricesAsync(ItemNo no)
        {
            AuctionQuerySalePrices data = await viewModel.EnsureSalePricesAsync(no);
            // Ignore if the popup closed or switched products meanwhile.
            if (!buyPopupOpen || currentBuyProduct == null || currentBuyProduct.ProductNo.Value != no.Value)
            {
                return;
            }
            ApplySalePrices(data, bpLow, bpAvg, bpHigh);
        }

        private void CloseBuyPopup()
        {
            buyPopupOpen = false;
            currentBuyProduct = null;
            SetHidden(buyPopup, true);
        }

        private void OnBuyConfirmClicked()
        {
            if (currentBuyProduct == null)
            {
                return;
            }
            string blockKey = viewModel.GetBuyBlockKey(currentBuyProduct);
            if (blockKey != null)
            {
                ToastConstraint(blockKey);
                return;
            }
            BuyAsync(currentBuyProduct.Id).Forget();
        }

        private async UniTaskVoid BuyAsync(AuctionProductId id)
        {
            bool ok = await viewModel.BuyAsync(id);
            CloseBuyPopup();
            if (ok)
            {
                ToastMsg.Show(L("Loc_Auction_Toast_Bought", "구매한 물품은 우편으로 배달됩니다"));
            }
        }

        // ───────────────────── Inline reregister popup ─────────────────────

        private void OpenReregisterPopup(AuctionProduct product)
        {
            currentReregisterProduct = product;
            long unit = AuctionHudViewModel.PerUnit(product.Price, product.Count);

            SetText(rrCurrent, NumberFormatter.FormatThousands(unit));
            if (rrInput != null)
            {
                rrInput.SetValueWithoutNotify(unit.ToString());
            }
            UpdateReregisterFee(unit);

            rrPopupOpen = true;
            SetHidden(rrPopup, false);
        }

        private void CloseReregisterPopup()
        {
            rrPopupOpen = false;
            currentReregisterProduct = null;
            SetHidden(rrPopup, true);
        }

        private void OnReregisterPriceChanged(ChangeEvent<string> evt)
        {
            long unit = long.TryParse(evt.newValue, out long v) ? v : 0;
            UpdateReregisterFee(unit);
        }

        private void UpdateReregisterFee(long unitPrice)
        {
            if (currentReregisterProduct == null)
            {
                return;
            }
            long total = unitPrice * currentReregisterProduct.Count;
            long fee = AuctionHudViewModel.FeeOf(total, AuctionListingFeePermil.Value);
            SetText(rrFee, NumberFormatter.FormatThousands(fee));
        }

        private void OnReregisterConfirmClicked()
        {
            if (currentReregisterProduct == null)
            {
                return;
            }
            long unit = rrInput != null && long.TryParse(rrInput.value, out long v) ? v : 0;
            long total = unit * currentReregisterProduct.Count;
            AuctionProductId id = currentReregisterProduct.Id;
            ReregisterAsync(id, total).Forget();
        }

        private async UniTaskVoid ReregisterAsync(AuctionProductId id, long totalPrice)
        {
            bool ok = await viewModel.ReregisterAsync(id, totalPrice);
            CloseReregisterPopup();
            if (ok)
            {
                ToastMsg.Show(L("Loc_Auction_Toast_Reregistered", "만료된 물품을 다시 등록했습니다"));
            }
        }

        // ───────────────────── 시세 rendering ─────────────────────

        private void RenderSalePrices(ItemNo no, Label lowLabel, Label avgLabel, Label highLabel)
        {
            AuctionQuerySalePrices cached = viewModel.GetSalePrices(no);
            if (cached != null)
            {
                ApplySalePrices(cached, lowLabel, avgLabel, highLabel);
            }
            else
            {
                SetText(lowLabel, "—");
                SetText(avgLabel, "—");
                SetText(highLabel, "—");
                LoadSellSalePricesAsync(no, lowLabel, avgLabel, highLabel).Forget();
            }
        }

        private async UniTaskVoid LoadSellSalePricesAsync(ItemNo no, Label lowLabel, Label avgLabel, Label highLabel)
        {
            AuctionQuerySalePrices data = await viewModel.EnsureSalePricesAsync(no);
            if (!viewModel.HasSellSelection || viewModel.SelectedSellItem.Value.Value != no.Value)
            {
                return;
            }
            ApplySalePrices(data, lowLabel, avgLabel, highLabel);
        }

        // Renders the three 시세 cells (sell panel AND buy popup share this). Values use the
        // compact metric format (12.3K / 1.2M): the cells are sized by the space-between price
        // row, so a full thousands-separated price would collide once prices grow.
        //
        // Three distinct states:
        //   - data == null      → the fetch FAILED (network/server error). Leave the "—"
        //                         placeholder the caller already set; overwriting it would
        //                         falsely claim "confirmed no market history."
        //   - data.Count <= 0   → a successful query with no sale history → show "0".
        //   - otherwise         → the real min/avg/max.
        private void ApplySalePrices(AuctionQuerySalePrices data, Label lowLabel, Label avgLabel, Label highLabel)
        {
            if (data == null)
            {
                return;
            }
            if (data.Count <= 0)
            {
                SetText(lowLabel, "0");
                SetText(avgLabel, "0");
                SetText(highLabel, "0");
                return;
            }
            SetText(lowLabel, NumberFormatter.FormatCompact((long)data.Min, 1));
            SetText(avgLabel, NumberFormatter.FormatCompact((long)data.Avg, 1));
            SetText(highLabel, NumberFormatter.FormatCompact((long)data.Max, 1));
        }

        // ───────────────────── Shared helpers ─────────────────────

        private void AddRowIcon(VisualElement row, AuctionProduct product, string extraClass, CancellationToken ct)
        {
            CmsItemRow itemRow = cms.GetItem(product.ProductNo);
            var icon = new ItemIconView();
            icon.AddToClassList("item-icon--tile");
            icon.AddToClassList(extraClass);
            EItemGrade grade = itemRow != null ? itemRow.ItemGrade : EItemGrade.Common;
            icon.Bind(null, grade, 0, 0, showQuantity: false);
            row.Add(icon);
            if (itemRow != null && !string.IsNullOrEmpty(itemRow.Image))
            {
                LoadIconAsync(icon, itemRow.Image, grade, 0, false, ct).Forget();
            }
        }

        private async UniTaskVoid LoadIconAsync(
            ItemIconView icon, string address, EItemGrade grade, long qty, bool showQty, CancellationToken ct)
        {
            try
            {
                Texture2D tex = await iconService.LoadIconAsync(address, ct);
                if (tex == null || ct.IsCancellationRequested)
                {
                    return;
                }
                icon.Bind(tex, grade, qty, 0, showQuantity: showQty, compact: showQty);
            }
            catch (OperationCanceledException)
            {
            }
        }

        // Colors a rarity chip by grade (no text — the color is the cue; avoids depending on a
        // localized grade name that may not exist in the enum-text table).
        private static void SetRarity(VisualElement chip, EItemGrade grade)
        {
            if (chip == null)
            {
                return;
            }
            chip.RemoveFromClassList("item-icon--grade-common");
            chip.RemoveFromClassList("item-icon--grade-uncommon");
            chip.RemoveFromClassList("item-icon--grade-rare");
            chip.RemoveFromClassList("item-icon--grade-epic");
            chip.RemoveFromClassList("item-icon--grade-legendary");
            chip.RemoveFromClassList("item-icon--grade-mythic");
            chip.AddToClassList("item-icon--grade-" + GradeSuffix(grade));
        }

        private static string GradeSuffix(EItemGrade grade)
        {
            switch (grade)
            {
                case EItemGrade.Common: return "common";
                case EItemGrade.Uncommon: return "uncommon";
                case EItemGrade.Rare: return "rare";
                case EItemGrade.Epic: return "epic";
                case EItemGrade.Legendary: return "legendary";
                case EItemGrade.Mythic: return "mythic";
                default: return "common";
            }
        }

        private string FormatTimeLeft(long secondsLeft)
        {
            long minutes = secondsLeft / 60;
            string min = L("Loc_Auction_Unit_Min", "분");
            string hour = L("Loc_Auction_Unit_Hour", "시간");
            string day = L("Loc_Auction_Unit_Day", "일");
            if (minutes < 60)
            {
                return minutes + min;
            }
            long hours = minutes / 60;
            long remMin = minutes % 60;
            if (hours < 24)
            {
                return remMin > 0 ? $"{hours}{hour} {remMin}{min}" : $"{hours}{hour}";
            }
            long days = hours / 24;
            long remHour = hours % 24;
            return $"{days}{day} {remHour}{hour}";
        }

        private static string FormatDate(long unixSec)
        {
            DateTimeOffset dt = DateTimeOffset.FromUnixTimeSeconds(unixSec).ToLocalTime();
            return $"{dt.Month:00}.{dt.Day:00} {dt.Hour:00}:{dt.Minute:00}";
        }

        // permil → "N%" (5% / 15%), dropping a trailing ".0"; NOT the design's flat 15%.
        private static string PercentOf(int permil)
        {
            return (permil / 10f).ToString("0.#") + "%";
        }

        private string L(string key, string fallback) => CmsLocalization.Get(LocTable, key, fallback);

        private void ToastConstraint(string key)
        {
            ToastMsg.Show(CmsLocalization.Get(ConstraintTable, key, ConstraintFallback(key)));
        }

        // Korean fallbacks for the client-guard keys, shown when the ConstraintMessage table
        // lacks the entry (the parallel session adds the real KO/EN rows).
        private static string ConstraintFallback(string key)
        {
            switch (key)
            {
                case "Loc_Auction_CannotBuyOwn": return "자신의 매물은 구매할 수 없습니다";
                case "Loc_Auction_PriceOutOfRange": return "판매가가 허용 범위를 벗어났습니다";
                case "Loc_Auction_QtyExceedsOwned": return "보유 수량보다 많이 판매할 수 없습니다";
                case "Loc_Auction_MaxListings": return "등록 가능한 매물 수를 초과했습니다";
                default: return key;
            }
        }

        private static void SetText(TextElement element, string text)
        {
            if (element != null)
            {
                element.text = text;
            }
        }

        private void SetNavText(Button nav, string labelKey, string labelKo)
        {
            if (nav == null)
            {
                return;
            }
            var label = nav.Q<Label>(className: "auction-hud__nav-label");
            SetText(label, L(labelKey, labelKo));
        }

        private static void SetHidden(VisualElement element, bool hidden)
        {
            if (element == null)
            {
                return;
            }
            element.EnableInClassList("hidden", hidden);
        }

        private static void ReplaceCts(ref CancellationTokenSource cts)
        {
            cts?.Cancel();
            cts?.Dispose();
            cts = new CancellationTokenSource();
        }

        private void CancelAllIconLoads()
        {
            sellInvIconCts?.Cancel();
            sellInvIconCts?.Dispose();
            sellPanelIconCts?.Cancel();
            sellPanelIconCts?.Dispose();
            listingsIconCts?.Cancel();
            listingsIconCts?.Dispose();
            historyIconCts?.Cancel();
            historyIconCts?.Dispose();
            buyPopupIconCts?.Cancel();
            buyPopupIconCts?.Dispose();
        }

        private static long NowUnixSec() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }
}
