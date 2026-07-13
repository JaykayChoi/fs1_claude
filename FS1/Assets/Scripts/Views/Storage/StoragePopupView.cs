using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Popup;
using FS1.Core.Toast;
using FS1.Core.UI;
using FS1.Factories;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network.Errors;
using FS1.ViewModels.Storage;
using FS1.Views.Port;
using VContainer;

namespace FS1.Views.Storage
{
    /// <summary>
    /// Warehouse (창고) + ship-hold (선창) popup. The warehouse lists the player's owned
    /// items + facilities (merged by <see cref="StoragePopupViewModel"/>) in a 6-column
    /// grid filtered by category tabs (전체 sentinel + EInventoryCategory). When the first
    /// fleet is docked at the homestead (port 1) the popup also shows the narrower ship-hold
    /// panel to the right; otherwise the warehouse panel shows alone, centered.
    ///
    /// The ship hold lists the first fleet's cargo manifest (via
    /// <see cref="StoragePopupViewModel.BuildShipHoldEntries"/>) in a single non-filtering
    /// 1함대 tab, with capacity = carried amount / cargo cap. Parameterless — opened
    /// via the generic <c>PopupFactory&lt;StoragePopupView&gt;</c>; data is re-read live on
    /// every open, so reopening after a trade buy reflects the new cargo.
    ///
    /// Goods cells can be DRAGGED across the warehouse↔ship-hold boundary to load/unload. The
    /// drag spawns a translucent enlarged clone of the cell's <see cref="ItemIconView"/> (a
    /// "ghost") that follows the pointer/finger while the original cell stays static; a valid
    /// drop over the opposite panel opens the shared <see cref="ItemQuantityPopupView"/> (via
    /// <see cref="ItemQuantityPopupFactory"/>) to pick the move quantity, whose
    /// <c>OnConfirm</c> fires the load/unload. Mouse/pen arms the drag on the 8px travel
    /// threshold; touch arms on a ~0.3s long-press (so a quick swipe still scrolls the grid).
    ///
    /// Each warehouse cell's <see cref="ItemIconView"/> gets
    /// <see cref="ItemIconView.EnableTooltip"/>, so pressing it shows the shared
    /// <see cref="ItemTooltip"/> (click-anchored card) automatically.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class StoragePopupView : PopupViewBase
    {
        // 퀘스트 추적용 식별자 — 이 팝업이 열리고 닫힐 때 PopupViewBase 가 PopupVisibilityState 에
        // 기록한다. MainQuestGuide 의 UnloadAllButton 가이드가 IsOpen(EUiView.Storage) 로
        // 창고 버튼 → 모두 하역 버튼 단계를 전이한다.
        protected override EUiView? ViewKey => EUiView.Storage;

        private const string LocTable = "CommonUI";
        private const string LocStorageTitle = "Loc_Top_Storage";
        private const string LocShipHoldTitle = "Loc_Storage_ShipHold";
        private const string LocAllTab = "Loc_Top_All";
        private const string LocCapacityPrefix = "Loc_Storage_Capacity";
        private const string LocFleet1Tab = "Loc_Storage_Fleet1";
        private const string LocMoveAll = "Loc_Storage_MoveAll";
        private const string LocStorageLevelUp = "Loc_Storage_LevelUp";
        private const string LocStorageMaxLevel = "Loc_Storage_MaxLevel";
        // Required-level lock label. A format string with a {0} slot for the level number,
        // so translations can reorder the number relative to the surrounding text.
        private const string LocStorageRequiredLevel = "Loc_Storage_RequiredLevel";
        // Shared "재료 부족" toast (CommonUI), reused for the 창고 레벨업 material-short guard exactly as
        // ProductionPopupView does — this key lives in CommonUI, NOT ConstraintMessage.
        private const string LocNotEnoughItem = "Loc_NotEnoughItem";

        private const string StorageIconAddress = "Icon_Facility_Storage";

        // Drag distance (panel px) past which a goods-cell press becomes a move drag. Mirrors
        // ScrollViewDragScroll.DragThreshold (8px) so the two gestures feel identical and a
        // tiny jitter never starts a move. Below the threshold the press is a plain tap (the
        // ItemIconView tooltip still works because ClickEvent doesn't capture the pointer).
        private const float MoveDragThreshold = 8f;

        // Touch long-press duration (ms) the press must be held (without crossing
        // MoveDragThreshold) before the drag arms. Below this, a touch is a tap (tooltip) and a
        // travelling touch is a grid swipe — so the drag never steals a scroll/tap on touch.
        private const int TouchLongPressMs = 300;

        // Unique marker class on the drag ghost wrapper. The AC5 leak probe asserts zero
        // elements of THIS class remain under root after every drag/close path.
        private const string DragGhostClass = "storage-popup__drag-ghost";

        // Sizes are fixed at the 1920×1080 reference (per UI_TOOLKIT.md); PanelSettings
        // scales for other devices. Square cells use a fixed width=height (UI Toolkit has no
        // aspect-ratio). CellSize/CellMargin MUST match the .storage-popup__cell USS
        // width/height/margin. The grid is built as explicit `Columns`-wide nowrap rows
        // (LayoutRows), so the column count is STRUCTURAL — a cell can never wrap to a new row
        // from device pixel-rounding. The panel widths in storage-popup-view.uss are
        // columns * (CellSize + 2*CellMargin) + 18*2 padding + 2*2 border PLUS ~12px slack
        // (창고 6 → 880px, 선창 5 → 742px) so a pixel-snapped full row is never clipped at the panel
        // edge — see the panel-width comment in the USS. CellMargin also feeds the row / pad math.
        private const float CellSize = 122f;
        private const float CellMargin = 8f;
        private const int WarehouseColumns = 6;
        private const int ShipHoldColumns = 5;

        // Shared vertical gradient (storage_popup3 cell fill), assigned to every cell's
        // backgroundImage. Created lazily, destroyed in OnDestroy (runtime textures leak
        // otherwise — CLIENT_RULE §12).
        private Texture2D cellGradient;

        private StoragePopupViewModel viewModel;
        private IItemIconService iconService;
        private ItemQuantityPopupFactory itemQuantityPopupFactory;


        // The translucent ghost that follows the pointer during a drag (a clone of the dragged
        // cell's icon). Null when no drag is in progress; spawned on arm, removed on every
        // up/cancel/close path. Lives as a DIRECT child of root (never inside a clipped panel).
        private VisualElement dragGhost;

        // Half the ghost's known width, cached at spawn. MoveGhost centers the ghost on the
        // pointer using THIS instead of dragGhost.resolvedStyle.width, which is NaN until the
        // first layout pass — reading it on the spawn frame yields a NaN left/top and renders
        // the ghost at (0,0) (a one-frame flash in the top-left corner) before the next move.
        private float dragGhostHalf;

        // The currently-scheduled touch long-press timer, tracked on the View so it can be
        // cancelled from OnPopupClosed / OnDestroy (the cached popup is reused, so a timer
        // pending at close would otherwise fire later against stale per-cell state). Null when
        // no long-press is pending. Set when a touch-down schedules it; cleared on fire/cancel.
        private IVisualElementScheduledItem activeLongPress;

        // Whether OnItemsChanged is subscribed to the ViewModel's WarehouseChanged event. Tracked
        // so the subscribe/unsubscribe stays balanced across open/close (the popup is cached + reused).
        private bool itemsChangedSubscribed;

        // Whether OnFleetCargoChanged is subscribed to the ViewModel's CargoChanged event. Same
        // open/close balance discipline as itemsChangedSubscribed.
        private bool cargoChangedSubscribed;

        private Button warehouseClose;
        private Button shipHoldClose;
        private Button moveAllButton;
        private VisualElement shipHoldPanel;
        private VisualElement warehousePanel;
        private VisualElement warehouseHeaderIcon;
        private bool storageIconLoaded;

        // 창고 레벨업 button + its inner rows (label / material-cost / lock). All queried once and
        // driven by RefreshLevelUpButton, which toggles cost vs lock vs max-level and fills the cost.
        private Button levelUpButton;
        private Label levelUpLabel;
        private VisualElement levelUpCostRow;
        private VisualElement levelUpLockRow;
        private Label levelUpLockLabel;
        // Whether OnStorageLevelChanged is subscribed to the VM's StorageLevelChanged event. Kept
        // open/close-balanced like the other two subscriptions (the popup is cached + reused).
        private bool storageLevelChangedSubscribed;
        // Cancels in-flight level-up cost-icon loads; replaced on every button rebuild so a fast
        // refresh (item/level change) never binds a stale texture to a reused cost icon.
        private CancellationTokenSource levelUpIconCts;

        private StoragePanel warehouse;
        private StoragePanel shipHold;

        private bool elementsQueried;

        [Inject]
        public void Construct(
            StoragePopupViewModel viewModel, IItemIconService iconService,
            ItemQuantityPopupFactory itemQuantityPopupFactory)
        {
            this.viewModel = viewModel;
            this.iconService = iconService;
            this.itemQuantityPopupFactory = itemQuantityPopupFactory;
        }

        protected override void OnPopupOpened()
        {
            if (!elementsQueried)
            {
                QueryElements();
                if (warehouseClose != null)
                {
                    warehouseClose.clicked += RequestClose;
                }
                if (shipHoldClose != null)
                {
                    shipHoldClose.clicked += RequestClose;
                }
                if (moveAllButton != null)
                {
                    // 모두 하역 — unload the entire hold back into the warehouse in one call
                    // (mirrors ProductionPopupView's single-call collect-all wiring). Wired
                    // once on the cached prefab's stable button.
                    moveAllButton.clicked += OnMoveAllClicked;
                }
                if (levelUpButton != null)
                {
                    // 창고 레벨업 — upgrade the placed storage. Wired once on the stable button;
                    // the per-state cost/lock rendering is done by RefreshLevelUpButton per open.
                    levelUpButton.clicked += OnLevelUpClicked;
                }
                ConfigureGrid(warehouse);
                ConfigureGrid(shipHold);
                elementsQueried = true;
            }

            // Rebuild the warehouse grid whenever the inventory changes (a load/unload's
            // ItemDiff lands here too). Subscribed per-open to the ViewModel's WarehouseChanged
            // (not the store directly — CLIENT_RULE §10.2), unsubscribed on close, so the cached
            // popup never holds a live subscription while hidden.
            if (!itemsChangedSubscribed)
            {
                viewModel.WarehouseChanged += OnItemsChanged;
                itemsChangedSubscribed = true;
            }

            // Rebuild the ship-hold (and warehouse) when a cargo move refreshes the fleet cache.
            // The fleet store raises this AFTER updating its cargo (inside PublishL2CResponse), so
            // — unlike the request onSuccess callback, which fires while the store is still stale —
            // the grids here always read the post-move cargo. This is what makes the 선창 grid
            // reflect a load/unload immediately. Routed through the ViewModel's CargoChanged event.
            if (!cargoChangedSubscribed)
            {
                viewModel.CargoChanged += OnFleetCargoChanged;
                cargoChangedSubscribed = true;
            }

            // Rebuild the 창고 레벨업 button when the placed storage changes (a level-up applied via
            // the FacilityLevelUpStorage store event → StorageLevelChanged). Subscribed per-open,
            // dropped on close (the cached popup holds no live subscription while hidden).
            if (!storageLevelChangedSubscribed)
            {
                viewModel.StorageLevelChanged += OnStorageLevelChanged;
                storageLevelChangedSubscribed = true;
            }

            // Drive the ViewModel's store observation with the popup's open/close lifecycle, so the
            // underlying stores are observed only while this cached popup is visible.
            viewModel.BeginObserving();

            // Load the warehouse header icon once (Addressables-backed, like the top bar).
            if (!storageIconLoaded && warehouseHeaderIcon != null)
            {
                storageIconLoaded = true;
                LoadStorageHeaderIconAsync().Forget();
            }

            // Decide layout: the ship hold appears only when the first fleet is home.
            bool atHomestead = viewModel.IsFirstFleetAtHomestead();
            if (shipHoldPanel != null)
            {
                shipHoldPanel.style.display = atHomestead ? DisplayStyle.Flex : DisplayStyle.None;
            }
            // The close button sits on the rightmost visible panel header — the ship hold when
            // split, otherwise the warehouse (matching the HTML, which puts it on 선창).
            if (warehouseClose != null)
            {
                warehouseClose.style.display = atHomestead ? DisplayStyle.None : DisplayStyle.Flex;
            }
            if (shipHoldClose != null)
            {
                shipHoldClose.style.display = atHomestead ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (moveAllButton != null)
            {
                moveAllButton.text = L(LocMoveAll);
            }

            warehouse.Title.text = L(LocStorageTitle);
            warehouse.Capacity.text = CapacityText(viewModel.WarehouseCapacityText());
            RebuildTabs(warehouse);
            SelectTab(warehouse, 0);                         // 전체(All) by default
            RefreshLevelUpButton();                          // 창고 레벨업 cost/lock/max state

            if (atHomestead)
            {
                shipHold.Title.text = L(LocShipHoldTitle);
                shipHold.Capacity.text = CapacityText(viewModel.ShipHoldCapacityText());
                RebuildTabs(shipHold);
                SelectTab(shipHold, 0);
            }
        }

        protected override void OnPopupClosed()
        {
            CancelGridLoads(warehouse);
            CancelGridLoads(shipHold);
            // Drop the ViewModel-event subscriptions while the cached popup is hidden (re-added on
            // the next open) — symmetric with the OnPopupOpened subscribe. StopObserving then
            // releases the VM's own store subscription so nothing observes the stores while hidden.
            if (itemsChangedSubscribed)
            {
                viewModel.WarehouseChanged -= OnItemsChanged;
                itemsChangedSubscribed = false;
            }
            if (cargoChangedSubscribed)
            {
                viewModel.CargoChanged -= OnFleetCargoChanged;
                cargoChangedSubscribed = false;
            }
            if (storageLevelChangedSubscribed)
            {
                viewModel.StorageLevelChanged -= OnStorageLevelChanged;
                storageLevelChangedSubscribed = false;
            }
            CancelLevelUpIconLoads();
            viewModel.StopObserving();
            // Cancel any pending touch long-press + drop a half-finished drag ghost so a
            // re-open (the popup is cached) starts clean and no stale timer fires later.
            CancelLongPress();
            RemoveGhost();
            // Dismiss any open tooltip (programmatic close doesn't fire the outside-press
            // dismiss; the grid teardown covers tab/list rebuilds).
            ItemTooltip.Hide();
        }

        // The inventory changed (a load/unload's ItemDiff, or any other item mutation). Rebuild
        // the warehouse grid so its counts/cells track current stock. The ship-hold grid tracks
        // the fleet cargo separately via OnFleetCargoChanged.
        private void OnItemsChanged()
        {
            if (warehouse.HasItems)
            {
                PopulateGrid(warehouse);
            }
            // The material affordability (red-when-short counts) tracks the combined warehouse +
            // docked-선창 pool, so a spend/gain elsewhere must recolor the 창고 레벨업 cost while the
            // popup is open. (The cargo side is also covered by OnFleetCargoChanged.)
            RefreshLevelUpButton();
        }

        // The placed storage changed (a 창고 레벨업 applied its FacilityLevelUpStorage event →
        // FacilityStore.PlacedStorageLevel advanced). Refresh the capacity readout (its max grew)
        // and rebuild the button for the NEW next level (new cost / lock / possibly max).
        private void OnStorageLevelChanged()
        {
            warehouse.Capacity.text = CapacityText(viewModel.WarehouseCapacityText());
            RefreshLevelUpButton();
        }

        // A cargo move (load/unload/unloadAll) refreshed the fleet cache. Rebuild BOTH grids from
        // the now-current stores: the ship-hold (cargo) and the warehouse (whose capacity total
        // also shifts as goods move in/out). Fires only while the popup is open (subscribed per
        // open) and only after FleetStore has applied the move, so the grids never show stale cargo.
        private void OnFleetCargoChanged()
        {
            RebuildBothGrids();
            // The 선창 hold counts toward the level-up material pool (CombinedOwned), so a cargo
            // change can flip a material's affordability — recolor the cost while the popup is open.
            RefreshLevelUpButton();
        }

        protected override void OnLocaleChanged()
        {
            // Re-resolve tab labels + item names (CMS text), titles, and capacity on a
            // locale switch while the popup is open.
            warehouse.Title.text = L(LocStorageTitle);
            warehouse.Capacity.text = CapacityText(viewModel.WarehouseCapacityText());
            RebuildTabs(warehouse);
            SelectTab(warehouse, warehouse.SelectedTabIndex);

            if (shipHoldPanel != null && shipHoldPanel.style.display == DisplayStyle.Flex)
            {
                shipHold.Title.text = L(LocShipHoldTitle);
                shipHold.Capacity.text = CapacityText(viewModel.ShipHoldCapacityText());
                RebuildTabs(shipHold);
                SelectTab(shipHold, shipHold.SelectedTabIndex);
            }
        }

        private void QueryElements()
        {
            warehouseClose = root.Q<Button>("storage-popup__wh-close");
            shipHoldClose = root.Q<Button>("storage-popup__sh-close");
            moveAllButton = root.Q<Button>("storage-popup__sh-moveall");
            shipHoldPanel = root.Q<VisualElement>("storage-popup__shiphold");
            warehousePanel = root.Q<VisualElement>("storage-popup__warehouse");
            warehouseHeaderIcon = root.Q<VisualElement>("storage-popup__wh-icon");

            levelUpButton = root.Q<Button>("storage-popup__wh-levelup");
            levelUpLabel = root.Q<Label>("storage-popup__wh-levelup-label");
            levelUpCostRow = root.Q<VisualElement>("storage-popup__wh-levelup-cost");
            levelUpLockRow = root.Q<VisualElement>("storage-popup__wh-levelup-lock");
            levelUpLockLabel = root.Q<Label>("storage-popup__wh-levelup-lock-label");

            warehouse = new StoragePanel
            {
                Title = root.Q<StrokeFillLabel>("storage-popup__wh-title"),
                Capacity = root.Q<Label>("storage-popup__wh-capacity"),
                TabsRow = root.Q<VisualElement>("storage-popup__wh-tabs"),
                Grid = root.Q<ScrollView>("storage-popup__wh-grid"),
                GridInner = root.Q<VisualElement>("storage-popup__wh-grid-inner"),
                HasItems = true,
                Columns = WarehouseColumns,
            };
            shipHold = new StoragePanel
            {
                Title = root.Q<StrokeFillLabel>("storage-popup__sh-title"),
                Capacity = root.Q<Label>("storage-popup__sh-capacity"),
                TabsRow = root.Q<VisualElement>("storage-popup__sh-tabs"),
                Grid = root.Q<ScrollView>("storage-popup__sh-grid"),
                GridInner = root.Q<VisualElement>("storage-popup__sh-grid-inner"),
                HasItems = false,
                Columns = ShipHoldColumns,
            };
        }

        private void ConfigureGrid(StoragePanel panel)
        {
            if (panel.Grid == null)
            {
                return;
            }
            ScrollViewDragScroll.Enable(panel.Grid, ScrollAxis.Vertical);
            panel.Grid.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            panel.Grid.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            // Re-lay the rows (+ empty padding) when the grid viewport resolves / resizes. Cells
            // are a fixed size from USS — this only adjusts how many rows / filler cells show.
            panel.Grid.RegisterCallback<GeometryChangedEvent>(_ => LayoutRows(panel));
        }

        private async UniTaskVoid LoadStorageHeaderIconAsync()
        {
            Texture2D tex;
            try
            {
                tex = await iconService.LoadIconAsync(StorageIconAddress, this.GetCancellationTokenOnDestroy());
            }
            catch (System.OperationCanceledException)
            {
                return;
            }
            if (tex != null && warehouseHeaderIcon != null)
            {
                warehouseHeaderIcon.style.backgroundImage = new StyleBackground(tex);
            }
        }

        // ── Tabs ──────────────────────────────────────────────────────────────────

        private void RebuildTabs(StoragePanel panel)
        {
            if (panel.TabsRow == null)
            {
                return;
            }
            panel.TabsRow.Clear();
            panel.TabButtons.Clear();

            // Ship hold: a single non-filtering "1함대" tab — the client has one fleet, and
            // the hold has no categories.
            if (!panel.HasItems)
            {
                Button fleetTab = CreateTab(L(LocFleet1Tab));
                fleetTab.clicked += () => SelectTab(panel, 0);
                panel.TabsRow.Add(fleetTab);
                panel.TabButtons.Add(fleetTab);
                return;
            }

            // Index 0 — the 전체(All) sentinel (a client-only tab, not an enum member).
            Button allTab = CreateTab(L(LocAllTab));
            allTab.clicked += () => SelectTab(panel, 0);
            panel.TabsRow.Add(allTab);
            panel.TabButtons.Add(allTab);

            // Indices 1..N — EInventoryCategory tabs (Facility, Goods, Item).
            IReadOnlyList<EInventoryCategory> cats = viewModel.TabCategories;
            for (int i = 0; i < cats.Count; i++)
            {
                int tabIndex = i + 1;
                Button tab = CreateTab(viewModel.CategoryLabel(cats[i]));
                tab.clicked += () => SelectTab(panel, tabIndex);
                panel.TabsRow.Add(tab);
                panel.TabButtons.Add(tab);
            }
        }

        private static Button CreateTab(string label)
        {
            var tab = new Button { text = label };
            tab.AddToClassList("storage-popup__tab");
            return tab;
        }

        // Filter mapping (pinned): tab 0 = all; tab i>=1 = TabCategories[i-1].
        private void SelectTab(StoragePanel panel, int index)
        {
            if (index < 0 || index >= panel.TabButtons.Count)
            {
                index = 0;
            }
            panel.SelectedTabIndex = index;

            for (int i = 0; i < panel.TabButtons.Count; i++)
            {
                panel.TabButtons[i].EnableInClassList("storage-popup__tab--selected", i == index);
            }

            PopulateGrid(panel);
        }

        // ── Grid ──────────────────────────────────────────────────────────────────

        private void PopulateGrid(StoragePanel panel)
        {
            if (panel.Grid == null || panel.GridInner == null)
            {
                return;
            }

            // Clearing the grid detaches the old icons; if one owned the open tooltip it
            // dismisses itself, but Hide() here keeps it deterministic across tab switches.
            ItemTooltip.Hide();

            CancelGridLoads(panel);
            panel.GridCts = new CancellationTokenSource();
            CancellationToken ct = panel.GridCts.Token;

            panel.RealCells.Clear();
            panel.GridInner.Clear();

            // Warehouse: the merged item/facility list, filtered by the selected category
            // tab. Ship hold: the first fleet's cargo manifest (single 1함대 tab, no filter).
            // BuildItemCells fills panel.RealCells; LayoutRows then arranges them into nowrap rows.
            int realCount = panel.HasItems
                ? BuildItemCells(panel, viewModel.BuildEntries(), applyCategoryFilter: true, ct)
                : BuildItemCells(panel, viewModel.BuildShipHoldEntries(), applyCategoryFilter: false, ct);
            panel.RealCount = realCount;

            // Reset on every rebuild (open, tab switch, locale change) per UI_TOOLKIT §3.
            panel.Grid.scrollOffset = Vector2.zero;
            LayoutRows(panel);
        }

        // Builds one cell per entry into the panel's grid. The warehouse passes its merged
        // item/facility list with applyCategoryFilter = true (the selected category tab
        // narrows it); the ship hold passes the first fleet's cargo with the filter off (it
        // has a single non-filtering 1함대 tab). Returns the number of real (non-pad) cells.
        private int BuildItemCells(
            StoragePanel panel, List<StorageEntryVm> entries, bool applyCategoryFilter,
            CancellationToken ct)
        {
            int realCount = 0;
            // While the first fleet is docked at home the 선창 panel is shown, so goods cells also
            // get a 선적(warehouse) / 하역(ship-hold) button in their tooltip — a tap alternative to
            // the cross-panel drag. Only goods with a valid ItemNo are movable.
            bool docked = viewModel.IsFirstFleetAtHomestead();
            foreach (StorageEntryVm entry in entries)
            {
                if (applyCategoryFilter)
                {
                    if (panel.SelectedTabIndex == 0)
                    {
                        // 전체(All) never shows uncategorized (InventoryCategory == None) entries.
                        if (entry.Category == EInventoryCategory.None)
                        {
                            continue;
                        }
                    }
                    else
                    {
                        EInventoryCategory cat = viewModel.TabCategories[panel.SelectedTabIndex - 1];
                        if (entry.Category != cat)
                        {
                            continue;
                        }
                    }
                }

                StorageEntryVm captured = entry;
                // A plain VisualElement (not a Button): a Button's Clickable captures the
                // pointer on press, which blocks the ScrollView's drag-to-scroll.
                var cell = new VisualElement();
                cell.AddToClassList("storage-popup__cell");
                cell.style.backgroundImage = CellGradientBackground();

                // Storage cells supply their own dark backing (the cell), so the icon's
                // grade glow stays off (`item-icon--bg` is reward-only). The icon shows
                // the image + bottom grade bar + count over the cell.
                var icon = new ItemIconView();
                icon.Bind(null, entry.Grade, entry.Quantity, entry.EnhanceLevel,
                    showQuantity: true);
                // Pressing the icon shows the shared click-anchored tooltip (ClickEvent doesn't
                // capture the pointer, so drag-to-scroll still works). Goods cells, while docked,
                // also get a 선적/하역 action button in that tooltip — the tap equivalent of the
                // cross-panel drag, routed through the SAME BeginMove (the quantity popup).
                if (captured.IsGoods && captured.ItemNo.IsValid && docked)
                {
                    bool fromWarehouse = panel.HasItems;
                    string moveLabel = fromWarehouse
                        ? L("Loc_Storage_Load", "선적")
                        : L("Loc_Storage_Unload", "하역");
                    icon.EnableTooltip(captured.Name, captured.TypeText, captured.Description,
                        moveLabel, () => BeginMove(captured, fromWarehouse));
                }
                else
                {
                    icon.EnableTooltip(captured.Name, captured.TypeText, captured.Description);
                }
                cell.Add(icon);
                panel.RealCells.Add(cell);

                // Only goods cells are draggable across the warehouse↔ship-hold boundary —
                // facilities and other categories are immovable cargo. The drag manager
                // mirrors ScrollViewDragScroll (threshold + capture + StopPropagation), so a
                // small move scrolls the grid and only a release OVER the other panel triggers
                // a load/unload prompt.
                if (captured.IsGoods && captured.ItemNo.IsValid)
                {
                    RegisterGoodsCellDrag(cell, captured, panel.HasItems);
                }

                LoadCellIconAsync(icon, captured, ct).Forget();
                realCount++;
            }
            return realCount;
        }

        // Lay the panel's real cells (reused from panel.RealCells) plus empty padding into explicit
        // rows of EXACTLY `Columns` cells (.storage-popup__grid-row, flex row + nowrap). Because each
        // row is its own non-wrapping container, a cell can NEVER wrap to a new row from device
        // pixel-rounding — the column count is structural, not discovered by flex-wrap. The last real
        // row is padded to a full row and empty rows are added to fill the visible viewport (purely
        // cosmetic filler). Re-runs on populate and on the grid's GeometryChanged (viewport resolves /
        // resizes); re-entry guarded because rebuilding rows can bubble a layout pass.
        private void LayoutRows(StoragePanel panel)
        {
            if (panel == null || panel.Grid == null || panel.GridInner == null || panel.RelayingOut)
            {
                return;
            }
            float viewport = panel.Grid.contentRect.height;
            if (float.IsNaN(viewport) || viewport <= 1f)
            {
                return;                                  // not laid out yet; grid GeometryChanged re-calls
            }

            panel.RelayingOut = true;
            try
            {
                // Detach everything: the real cells survive in panel.RealCells (re-added below with
                // their icons + drag handlers intact); the old rows + pad cells are dropped.
                panel.GridInner.Clear();

                // Fill the visible rows (Ceil — a partial bottom row rounds up to a full row).
                float cellOuter = CellSize + 2f * CellMargin;
                int visibleRows = Mathf.Max(1, Mathf.CeilToInt(viewport / cellOuter));
                int realRows = Mathf.CeilToInt(panel.RealCount / (float)panel.Columns);
                int totalRows = Mathf.Max(visibleRows, realRows);
                int totalCells = totalRows * panel.Columns;

                VisualElement row = null;
                for (int i = 0; i < totalCells; i++)
                {
                    if (i % panel.Columns == 0)
                    {
                        row = new VisualElement();
                        row.AddToClassList("storage-popup__grid-row");
                        panel.GridInner.Add(row);
                    }

                    if (i < panel.RealCount)
                    {
                        row.Add(panel.RealCells[i]);     // reuse the real cell (icon + drag intact)
                    }
                    else
                    {
                        var empty = new VisualElement { pickingMode = PickingMode.Ignore };
                        empty.AddToClassList("storage-popup__cell");
                        empty.AddToClassList("storage-popup__cell--empty");
                        empty.style.backgroundImage = CellGradientBackground();
                        row.Add(empty);
                    }
                }
            }
            finally
            {
                panel.RelayingOut = false;
            }
        }

        private async UniTaskVoid LoadCellIconAsync(
            ItemIconView icon, StorageEntryVm entry, CancellationToken ct)
        {
            Texture2D tex;
            try
            {
                tex = await iconService.LoadIconAsync(entry.IconAddress, ct);
            }
            catch (System.OperationCanceledException)
            {
                return;
            }
            if (ct.IsCancellationRequested || tex == null)
            {
                return;
            }
            icon.Bind(tex, entry.Grade, entry.Quantity, entry.EnhanceLevel,
                showQuantity: true);
        }

        private static void CancelGridLoads(StoragePanel panel)
        {
            if (panel == null)
            {
                return;
            }
            panel.GridCts?.Cancel();
            panel.GridCts?.Dispose();
            panel.GridCts = null;
        }

        // The shared cell gradient as a StyleBackground (created lazily). storage_popup3
        // cell fill: a vertical gradient, lighter top → darker bottom (the rgba values
        // composited over the panel). One texture serves every cell; stretched to fill via
        // the USS scale-mode.
        private StyleBackground CellGradientBackground()
        {
            if (cellGradient == null)
            {
                cellGradient = UssGradient.CreateVertical(
                    new Color(55f / 255f, 60f / 255f, 59f / 255f),
                    new Color(39f / 255f, 44f / 255f, 43f / 255f));
            }
            return new StyleBackground(cellGradient);
        }

        // ── Drag-to-move (창고 ↔ 선창) ───────────────────────────────────────────────

        // Attach a pointer-drag gesture to one goods cell. The gesture extends
        // ScrollViewDragScroll's contract (the only in-repo drag precedent) to BOTH mouse/pen and
        // touch — the only difference between the two is WHEN the drag arms:
        //  - mouse/pen: arms once the pointer travels past MoveDragThreshold (8px), so a tiny
        //    jitter stays a tap (tooltip) and a sub-threshold drag still falls through to the
        //    ScrollView's own drag-scroll;
        //  - touch: arms on a ~0.3s long-press (TouchLongPressMs) that has NOT moved past the
        //    threshold. A pre-arm move past the threshold CANCELS the long-press and does NOT
        //    arm — that gesture is a swipe and must reach the native Elastic touch scroll
        //    (so we never StopPropagation on it).
        //  - all state is per-pointer (activePointerId), so a 2nd pointer can't drive it;
        //  - once armed we capture the pointer (so we still get PointerUp if it leaves the cell
        //    while dragging toward the other panel), spawn the follow-the-pointer ghost, and
        //    StopPropagation so the grid does not also scroll under the in-progress move;
        //  - on release, if armed AND the pointer is over the OPPOSITE panel, we open the
        //    quantity popup; otherwise it's a no-op (the ghost vanishes, nothing moves).
        // fromWarehouse selects the move direction (warehouse cell → load; ship-hold cell →
        // unload). All callbacks register at TrickleDown so the cell sees the pointer before
        // the icon's children, exactly like ScrollViewDragScroll.
        private void RegisterGoodsCellDrag(VisualElement cell, StorageEntryVm entry, bool fromWarehouse)
        {
            Vector2 pointerStart = Vector2.zero;
            bool tracking = false;
            bool armed = false;
            int activePointerId = -1;
            bool isTouch = false;
            // Last touch-move position, used by the long-press tick to (a) reject the tick when
            // the finger has swiped past the threshold and (b) place the ghost on arm. Defaults
            // to pointerStart so a long-press with NO intervening move still spawns the ghost at
            // the press point (never at (0,0)).
            Vector2 lastTouchPos = Vector2.zero;
            // The per-cell long-press timer. Mirrored into the View's activeLongPress so close/
            // destroy can cancel a timer that is still pending when the popup goes away.
            IVisualElementScheduledItem longPressItem = null;

            cell.RegisterCallback<PointerDownEvent>(e =>
            {
                pointerStart = e.position;
                lastTouchPos = e.position;
                activePointerId = e.pointerId;
                tracking = true;
                armed = false;
                isTouch = e.pointerType == UnityEngine.UIElements.PointerType.touch;

                if (isTouch)
                {
                    // Touch: schedule the long-press. It arms ONLY if, when it fires, the press is
                    // still tracking, not yet armed, has not swiped past the threshold, and no
                    // move is in flight. A pre-arm swipe cancels it (in PointerMove); an
                    // up/cancel/close cancels it too. Capturing the pointer + spawning the ghost
                    // here is what blocks the ScrollView from scrolling under the armed drag.
                    longPressItem = cell.schedule.Execute(() =>
                    {
                        activeLongPress = null;
                        if (!tracking || armed)
                        {
                            return;
                        }
                        if ((lastTouchPos - pointerStart).magnitude > MoveDragThreshold)
                        {
                            return;
                        }
                        armed = true;
                        cell.CapturePointer(activePointerId);
                        SpawnGhost(entry, lastTouchPos);
                    }).StartingIn(TouchLongPressMs);
                    activeLongPress = longPressItem;
                }
            }, TrickleDown.TrickleDown);

            cell.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!tracking || e.pointerId != activePointerId)
                {
                    return;
                }

                if (isTouch)
                {
                    lastTouchPos = e.position;
                    if (!armed)
                    {
                        // Disambiguate by direction — the grids scroll VERTICALLY, the cross-panel
                        // move is HORIZONTAL:
                        //  - a predominantly-horizontal swipe past the threshold is unambiguously a
                        //    move → arm NOW (don't wait for the long-press), capture the pointer
                        //    (which steals it from the native Elastic scroll) and StopPropagation so
                        //    the grid can't also scroll under the drag. This is the touch parity of
                        //    the mouse path's 2D threshold, and the fix for "a sideways drag-to-move
                        //    only scrolled the grid";
                        //  - a predominantly-vertical swipe is a grid scroll → cancel the long-press
                        //    and let it fall through to the native Elastic scroll (no StopPropagation).
                        Vector2 d = (Vector2)e.position - pointerStart;
                        float adx = Mathf.Abs(d.x);
                        float ady = Mathf.Abs(d.y);
                        if (adx > MoveDragThreshold && adx >= ady)
                        {
                            CancelLocalLongPress(ref longPressItem);
                            armed = true;
                            cell.CapturePointer(activePointerId);
                            SpawnGhost(entry, e.position);
                            MoveGhost(e.position);
                            e.StopPropagation();
                            return;
                        }
                        if (ady > MoveDragThreshold)
                        {
                            CancelLocalLongPress(ref longPressItem);
                        }
                        return;
                    }
                    // Armed touch drag: move the ghost and swallow the event so the grid does not
                    // also scroll under the move.
                    MoveGhost(e.position);
                    e.StopPropagation();
                    return;
                }

                // Mouse/pen path.
                // A move drag requires the left button to be physically held. If we are still
                // "tracking" from an earlier press whose PointerUp the cell never saw — e.g. the
                // press was spent dismissing an open ItemTooltip (its card overlays the icon and
                // OnRootPointerDown closes it) — then a bare HOVER would otherwise cross the
                // threshold and arm a phantom drag that can never complete (no real release → no
                // move, plus a stuck ghost). Guard on pressedButtons (bit 0 = left): no button
                // down means this is a hover, never a drag — reset the stale state (clearing any
                // stuck ghost / capture) and bail, so only a genuine press-drag ever arms.
                if ((e.pressedButtons & 1) == 0)
                {
                    if (armed)
                    {
                        RemoveGhost();
                    }
                    if (cell.HasPointerCapture(e.pointerId))
                    {
                        cell.ReleasePointer(e.pointerId);
                    }
                    tracking = false;
                    armed = false;
                    activePointerId = -1;
                    return;
                }
                if (!armed)
                {
                    // Arm only after crossing the threshold — below it the press is still a tap
                    // (tooltip) or a grid drag-scroll, never a move. Use the 2D travel distance
                    // (not one axis) so a diagonal drag toward the other panel arms correctly.
                    float dist = (e.position - (Vector3)pointerStart).magnitude;
                    if (dist <= MoveDragThreshold)
                    {
                        return;
                    }
                    armed = true;
                    // Capture so we receive PointerUp even if the pointer leaves the cell while
                    // dragging toward the other panel — without this the drop is missed.
                    cell.CapturePointer(e.pointerId);
                    SpawnGhost(entry, e.position);
                }
                // Armed: follow the pointer with the ghost and swallow the move so the grid's
                // ScrollViewDragScroll does not also scroll under the in-progress move gesture.
                MoveGhost(e.position);
                e.StopPropagation();
            }, TrickleDown.TrickleDown);

            cell.RegisterCallback<PointerUpEvent>(e =>
            {
                // Always drop the ghost first — an invalid drop removes it instantly with no
                // snap-back (a valid drop also removes it before the popup opens).
                RemoveGhost();
                CancelLocalLongPress(ref longPressItem);

                bool wasArmed = armed;
                if (cell.HasPointerCapture(e.pointerId))
                {
                    cell.ReleasePointer(e.pointerId);
                }
                if (e.pointerId == activePointerId)
                {
                    tracking = false;
                    armed = false;
                    activePointerId = -1;
                }
                if (!wasArmed)
                {
                    return;                              // a tap / sub-threshold drag — nothing to move
                }
                e.StopPropagation();
                // A move drag ended: act only if the release is OVER the opposite panel.
                if (DroppedOnOppositePanel(e.position, fromWarehouse))
                {
                    BeginMove(entry, fromWarehouse);
                }
            }, TrickleDown.TrickleDown);

            cell.RegisterCallback<PointerCancelEvent>(e =>
            {
                RemoveGhost();
                CancelLocalLongPress(ref longPressItem);
                if (cell.HasPointerCapture(e.pointerId))
                {
                    cell.ReleasePointer(e.pointerId);
                }
                if (e.pointerId == activePointerId)
                {
                    tracking = false;
                    armed = false;
                    activePointerId = -1;
                }
            }, TrickleDown.TrickleDown);
        }

        // Cancel a per-cell long-press timer (the local closure's copy) and clear the View-level
        // mirror if it points at the same timer. Pausing a scheduled item stops it from firing.
        private void CancelLocalLongPress(ref IVisualElementScheduledItem longPressItem)
        {
            if (longPressItem != null)
            {
                longPressItem.Pause();
                if (ReferenceEquals(activeLongPress, longPressItem))
                {
                    activeLongPress = null;
                }
                longPressItem = null;
            }
        }

        // Cancel whatever long-press is currently pending on the View (used by OnPopupClosed /
        // OnDestroy, which have no access to the per-cell closure). Idempotent.
        private void CancelLongPress()
        {
            activeLongPress?.Pause();
            activeLongPress = null;
        }

        // ── Drag ghost ──────────────────────────────────────────────────────────────

        // Spawn the translucent follow-the-pointer ghost: a clone of the dragged cell's
        // ItemIconView (grade bg + count + the item sprite). The sprite is loaded async
        // (LoadGhostIconAsync) — cached by iconService since the source cell already loaded it,
        // so it normally lands the same frame; grade bg + count render immediately meanwhile.
        // The wrapper is absolutely positioned, slightly enlarged + dimmed, and NON-interactive
        // (pickingMode Ignore on BOTH wrapper and inner icon — picking is per-element, not
        // inherited — so it can never eat a pointer event mid-drag). It is a DIRECT child of root
        // (sibling of the backdrop), NEVER inside a grid panel/ScrollView, because those clip with
        // overflow:hidden and would crop the ghost as it crosses the boundary.
        private void SpawnGhost(StorageEntryVm entry, Vector2 panelPos)
        {
            RemoveGhost();

            var ghost = new VisualElement { name = "storage-popup__drag-ghost" };
            ghost.AddToClassList(DragGhostClass);
            ghost.pickingMode = PickingMode.Ignore;
            ghost.style.position = Position.Absolute;
            // Size relative to the fixed-1920 cell (CellSize), slightly enlarged. This is NOT
            // screen-derived sizing (UI_TOOLKIT §1) — it scales a fixed reference size.
            float ghostSize = CellSize * 1.08f;
            ghost.style.width = ghostSize;
            ghost.style.height = ghostSize;
            ghost.style.opacity = 0.85f;
            // Cache the half-extent now, while we know the size — MoveGhost must not read
            // resolvedStyle.width on the spawn frame (it is NaN before the first layout).
            dragGhostHalf = ghostSize * 0.5f;

            var icon = new ItemIconView { pickingMode = PickingMode.Ignore };
            // Same bind shape as the grid cell (no tooltip — a ghost is non-interactive). The
            // sprite starts null and is filled in by LoadGhostIconAsync; grade bg + count show now.
            icon.Bind(null, entry.Grade, entry.Quantity, entry.EnhanceLevel, showQuantity: true);
            ghost.Add(icon);

            root.Add(ghost);
            ghost.BringToFront();
            dragGhost = ghost;
            MoveGhost(panelPos);

            LoadGhostIconAsync(ghost, icon, entry, this.GetCancellationTokenOnDestroy()).Forget();
        }

        // Load the dragged item's sprite into the ghost icon. The texture is cached by iconService
        // (the source cell already loaded it), so this normally completes the same frame. Bind only
        // if THIS ghost is still the active one — a pointer-up / new drag swaps dragGhost, so a late
        // load must never paint a removed or replaced ghost.
        private async UniTaskVoid LoadGhostIconAsync(
            VisualElement ghost, ItemIconView icon, StorageEntryVm entry, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(entry.IconAddress))
            {
                return;
            }
            Texture2D tex;
            try
            {
                tex = await iconService.LoadIconAsync(entry.IconAddress, ct);
            }
            catch (System.OperationCanceledException)
            {
                return;
            }
            if (ct.IsCancellationRequested || tex == null || dragGhost != ghost)
            {
                return;
            }
            icon.Bind(tex, entry.Grade, entry.Quantity, entry.EnhanceLevel, showQuantity: true);
        }

        // Center the ghost on the pointer. panelPos is panel-space (the same space as worldBound
        // and the DroppedOnOppositePanel test); the ghost is absolutely positioned in the same
        // document, so the coordinates align. Subtract root's origin so a non-zero root offset
        // does not shift the ghost. Uses the cached dragGhostHalf (not resolvedStyle.width) so the
        // very first placement on the spawn frame is already centered (no top-left flash).
        private void MoveGhost(Vector2 panelPos)
        {
            if (dragGhost == null)
            {
                return;
            }
            float half = dragGhostHalf;
            Vector2 origin = root.worldBound.position;
            dragGhost.style.left = panelPos.x - origin.x - half;
            dragGhost.style.top = panelPos.y - origin.y - half;
        }

        // Remove the drag ghost. Idempotent (safe to call when no ghost exists) — every
        // up/cancel/close path calls it so the ghost can never leak.
        private void RemoveGhost()
        {
            dragGhost?.RemoveFromHierarchy();
            dragGhost = null;
        }

        // True when `panelPosition` (a panel-space pointer position) falls inside the panel the
        // cell is being dragged TO: a warehouse cell must drop on the ship-hold panel, a
        // ship-hold cell on the warehouse panel. worldBound is panel-space here (UI Toolkit
        // pointer positions and worldBound share the panel coordinate space), so a Contains
        // test is the boundary detection. A drop on the same panel or outside both is a no-op.
        private bool DroppedOnOppositePanel(Vector2 panelPosition, bool fromWarehouse)
        {
            VisualElement target = fromWarehouse ? shipHoldPanel : warehousePanel;
            if (target == null || target.style.display == DisplayStyle.None)
            {
                return false;
            }
            return target.worldBound.Contains(panelPosition);
        }

        // Open the shared quantity popup for a move. Computes the max from the VM (load: warehouse
        // stock vs hold room; unload: cargo amount vs warehouse room). Max 0 means there is
        // nothing to move (full hold / empty stock) — toast and abort rather than show an empty
        // popup. On confirm, the popup fires OnConfirm → ExecuteMove and closes itself.
        private void BeginMove(StorageEntryVm entry, bool fromWarehouse)
        {
            int max = fromWarehouse
                ? viewModel.MaxLoad(entry.ItemNo)
                : viewModel.MaxUnload(entry.ItemNo);
            if (max <= 0)
            {
                ToastMsg.Show(L("Loc_Storage_NoSpace", "옮길 수 없습니다"));
                return;
            }

            // TARGET capacity snapshot (display-only live preview): load → ship-hold used/max;
            // unload → warehouse used/max. The numeric accessors are the single source of the
            // cap (no fresh literal here). Warehouse max CAN be 0 (no storage placed); the popup
            // guards CapMax <= 0, so we just pass it through. The cap row never disables the
            // confirm button here because max is already capacity-clamped upstream (MaxLoad/
            // MaxUnload) — it is a saturating preview only.
            (int used, int capMax) target = fromWarehouse
                ? viewModel.ShipHoldCapacity()
                : viewModel.WarehouseCapacity();

            itemQuantityPopupFactory.Open(new ItemQuantityPopupParams
            {
                Sections = ItemQuantityPopupSections.Quantity
                    | ItemQuantityPopupSections.Capacity
                    | ItemQuantityPopupSections.Buttons,
                Max = max,
                CapUsed = target.used,
                CapMax = target.capMax,
                // Button labels as (key, fallback) so the popup relocalizes on a locale flip.
                // 선적 / 하역 are not yet in CommonUI — follow-up to add via the localization
                // workflow; the fallback shows meanwhile.
                ConfirmKey = fromWarehouse ? "Loc_Storage_Load" : "Loc_Storage_Unload",
                ConfirmFallback = fromWarehouse ? "선적" : "하역",
                CancelKey = "Loc_Common_Cancel",
                CancelFallback = "취소",
                OnConfirm = count => ExecuteMove(entry, fromWarehouse, count),
                // Header / Gold / Payment / UnitPrice left default — those sections are off.
            });
        }

        // Fire the load/unload request for `count`. The grids are NOT rebuilt in the request
        // callback — the transport invokes onSuccess BEFORE it applies the response to the stores,
        // so a rebuild there would read stale cargo (the original 선창-not-updating bug). Instead
        // the stores raise their own events after applying the move — ItemStore.ItemsChanged
        // (warehouse) and FleetStore.FleetCargoChanged (ship-hold) — which OnItemsChanged /
        // OnFleetCargoChanged handle. On error the framework toasts (EErrorHandle.Toast); we apply
        // NO optimistic UI, so a reject leaves both grids untouched. Re-entry is gated by the
        // global server-request input blocker (the decorated ICargoBackend raises the cover).
        private void ExecuteMove(StorageEntryVm entry, bool fromWarehouse, int count)
        {
            if (count <= 0)
            {
                return;
            }
            // The global quantity popup closes itself on confirm (RequestClose), so no hide here.
            if (fromWarehouse)
            {
                MoveLoadAsync(entry.ItemNo, count).Forget();
            }
            else
            {
                MoveUnloadAsync(entry.ItemNo, count).Forget();
            }
        }

        private async UniTaskVoid MoveLoadAsync(ItemNo itemNo, int count)
        {
            try
            {
                await viewModel.LoadCargoAsync(itemNo, count);
            }
            catch (Exception e)
            {
                Debug.LogError($"[StoragePopupView] LoadCargo failed: {e}");
            }
        }

        private async UniTaskVoid MoveUnloadAsync(ItemNo itemNo, int count)
        {
            try
            {
                await viewModel.UnloadCargoAsync(itemNo, count);
            }
            catch (Exception e)
            {
                Debug.LogError($"[StoragePopupView] UnloadCargo failed: {e}");
            }
        }

        // 모두 하역 (unload-all) button. Single backend call, mirroring ProductionPopupView's
        // collect-all wiring; the grids refresh via the store events (FleetCargoChanged /
        // ItemsChanged) after the response applies, not from here. async void is the sanctioned
        // signature for a UI event handler (CLIENT_RULE §10.7).
        private async void OnMoveAllClicked()
        {
            if (viewModel == null)
            {
                return;
            }
            try
            {
                await viewModel.UnloadAllCargoAsync();
            }
            catch (Exception e)
            {
                Debug.LogError($"[StoragePopupView] UnloadAllCargo failed: {e}");
            }
        }

        // ── 창고 레벨업 button ─────────────────────────────────────────────────────────

        // Render the 창고 레벨업 button for the current placed-storage state. Three visual states,
        // all driven by the ViewModel's pure predicates:
        //   - no storage placed → the button is hidden (nothing to upgrade);
        //   - max level         → disabled + greyed, "최대 레벨", no cost/lock;
        //   - level-locked      → the lock row (padlock + "Lv.N 필요"), cost hidden, STILL pressable;
        //   - otherwise         → the material-cost row (icons + red-when-short counts), pressable.
        // Called on open, on an inventory change (affordability recolor), and on a storage level-up.
        private void RefreshLevelUpButton()
        {
            if (levelUpButton == null)
            {
                return;
            }

            // Drop any in-flight cost-icon loads before we (maybe) rebuild or hide the row.
            CancelLevelUpIconLoads();

            if (!viewModel.HasPlacedStorage)
            {
                levelUpButton.style.display = DisplayStyle.None;
                return;
            }
            levelUpButton.style.display = DisplayStyle.Flex;

            bool isMax = viewModel.IsMaxLevel;
            levelUpButton.EnableInClassList("storage-popup__levelup--disabled", isMax);
            levelUpButton.SetEnabled(!isMax);

            if (isMax)
            {
                // 최대 레벨 — no next level; disabled, cost + lock hidden.
                if (levelUpLabel != null)
                {
                    levelUpLabel.text = L(LocStorageMaxLevel, "최대 레벨");
                }
                if (levelUpCostRow != null)
                {
                    levelUpCostRow.style.display = DisplayStyle.None;
                }
                if (levelUpLockRow != null)
                {
                    levelUpLockRow.style.display = DisplayStyle.None;
                }
                return;
            }

            if (levelUpLabel != null)
            {
                levelUpLabel.text = L(LocStorageLevelUp, "창고 레벨업");
            }

            if (viewModel.IsLevelLocked)
            {
                // Level gate: show the lock + required level INSTEAD of the cost row. The button
                // stays enabled — a press toasts Loc_StorageLevelLocked (OnLevelUpClicked).
                if (levelUpCostRow != null)
                {
                    levelUpCostRow.style.display = DisplayStyle.None;
                }
                if (levelUpLockRow != null)
                {
                    levelUpLockRow.style.display = DisplayStyle.Flex;
                }
                if (levelUpLockLabel != null)
                {
                    levelUpLockLabel.text = string.Format(
                        L(LocStorageRequiredLevel, "Lv.{0} 필요"), viewModel.RequiredUnlockLevel);
                }
                return;
            }

            // Unlocked: show the material cost (with the red-when-short cue). A press with any
            // material short toasts Loc_NotEnoughItem; otherwise it fires the upgrade.
            if (levelUpLockRow != null)
            {
                levelUpLockRow.style.display = DisplayStyle.None;
            }
            if (levelUpCostRow != null)
            {
                levelUpCostRow.style.display = DisplayStyle.Flex;
            }
            BuildLevelUpCost();
        }

        // Build the next-level material entries into the cost row: one [icon + count] pair per
        // material, the required count to the RIGHT of the icon (per the reference layout). The count
        // shows immediately; each icon texture is swapped in async. The count text is reddened (the
        // insufficient modifier) when the warehouse can't cover that material.
        private void BuildLevelUpCost()
        {
            if (levelUpCostRow == null)
            {
                return;
            }
            levelUpCostRow.Clear();
            levelUpIconCts = new CancellationTokenSource();
            CancellationToken ct = levelUpIconCts.Token;

            List<StoragePopupViewModel.StorageMaterialVm> materials =
                viewModel.BuildLevelUpMaterials();
            foreach (StoragePopupViewModel.StorageMaterialVm mat in materials)
            {
                // Entry: icon on the left, count on the right. Ignore picking so the whole button
                // stays pressable (the cost row itself is already picking-Ignore in UXML).
                var entry = new VisualElement();
                entry.AddToClassList("storage-popup__levelup-mat");
                entry.pickingMode = PickingMode.Ignore;

                var icon = new VisualElement();
                icon.AddToClassList("storage-popup__levelup-mat-icon");
                icon.pickingMode = PickingMode.Ignore;

                var count = new Label(mat.Amount.ToString());
                count.AddToClassList("storage-popup__levelup-mat-count");
                count.pickingMode = PickingMode.Ignore;
                if (viewModel.IsMaterialShort(mat.ItemNo, mat.Amount))
                {
                    count.AddToClassList("storage-popup__levelup-mat-count--insufficient");
                }

                entry.Add(icon);
                entry.Add(count);
                levelUpCostRow.Add(entry);
                LoadLevelUpIconAsync(icon, mat, ct).Forget();
            }
        }

        private async UniTaskVoid LoadLevelUpIconAsync(
            VisualElement icon, StoragePopupViewModel.StorageMaterialVm mat, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(mat.IconAddress))
            {
                return;
            }
            Texture2D tex;
            try
            {
                tex = await iconService.LoadIconAsync(mat.IconAddress, ct);
            }
            catch (System.OperationCanceledException)
            {
                return;
            }
            if (ct.IsCancellationRequested || tex == null)
            {
                return;
            }
            icon.style.backgroundImage = new StyleBackground(tex);
        }

        private void CancelLevelUpIconLoads()
        {
            levelUpIconCts?.Cancel();
            levelUpIconCts?.Dispose();
            levelUpIconCts = null;
        }

        // 창고 레벨업 click. Pressable in every non-max state: a client-guard toast blocks the two
        // doomed paths (level-locked → Loc_StorageLevelLocked, material-short → Loc_NotEnoughItem)
        // WITHOUT sending a request; otherwise fire the upgrade. On success the FacilityLevelUpStorage
        // L2C event refreshes the button via StorageLevelChanged. async void is the sanctioned UI
        // handler signature (CLIENT_RULE §10.7); mirrors OnMoveAllClicked's try/catch.
        private async void OnLevelUpClicked()
        {
            if (viewModel == null)
            {
                return;
            }
            // Max level is gated by the disabled button; defend anyway.
            if (viewModel.IsMaxLevel)
            {
                return;
            }

            // Level gate — a ConstraintMessage client-guard toast (mirrors GetChangeProductionBlockKey).
            string blockKey = viewModel.GetLevelUpBlockKey();
            if (blockKey != null)
            {
                ToastMsg.Show(CmsLocalization.Get("ConstraintMessage", blockKey, blockKey));
                return;
            }
            // Material sufficiency — the shared CommonUI "재료 부족" toast, reused exactly as
            // ProductionPopupView.OnProduceClicked (this key lives in CommonUI, not ConstraintMessage).
            if (viewModel.IsAnyMaterialShort)
            {
                ToastMsg.Show(L(LocNotEnoughItem));
                return;
            }

            try
            {
                await viewModel.LevelUpStorageAsync();
            }
            catch (Exception e)
            {
                Debug.LogError($"[StoragePopupView] LevelUpStorage failed: {e}");
            }
        }

        // Rebuild BOTH grids from current store state. Called from a cargo move's onSuccess (the
        // response has already updated ItemStore + FleetStore before onSuccess runs). The
        // warehouse is also rebuilt by OnItemsChanged, but rebuilding it here too is idempotent
        // and keeps the ship-hold (which has no store event) and warehouse in lockstep.
        private void RebuildBothGrids()
        {
            PopulateGrid(warehouse);
            warehouse.Capacity.text = CapacityText(viewModel.WarehouseCapacityText());
            if (shipHoldPanel != null && shipHoldPanel.style.display == DisplayStyle.Flex)
            {
                PopulateGrid(shipHold);
                shipHold.Capacity.text = CapacityText(viewModel.ShipHoldCapacityText());
            }
        }

        protected override void OnDestroy()
        {
            // Cancel a still-pending touch long-press + drop any drag ghost so a destroy mid-drag
            // (the cached popup is reused / torn down) leaks neither a timer nor a ghost element.
            CancelLongPress();
            RemoveGhost();
            CancelLevelUpIconLoads();
            // Runtime textures are not GC'd — destroy the cell gradient (CLIENT_RULE §12).
            if (cellGradient != null)
            {
                UnityEngine.Object.Destroy(cellGradient);
                cellGradient = null;
            }
            // Defensive: drop the subscriptions if the popup is destroyed while open (OnPopupClosed
            // normally clears them first). Guarded on viewModel in case the popup is torn down
            // before it was ever constructed/opened.
            if (viewModel != null)
            {
                if (itemsChangedSubscribed)
                {
                    viewModel.WarehouseChanged -= OnItemsChanged;
                    itemsChangedSubscribed = false;
                }
                if (cargoChangedSubscribed)
                {
                    viewModel.CargoChanged -= OnFleetCargoChanged;
                    cargoChangedSubscribed = false;
                }
                if (storageLevelChangedSubscribed)
                {
                    viewModel.StorageLevelChanged -= OnStorageLevelChanged;
                    storageLevelChangedSubscribed = false;
                }
                viewModel.StopObserving();
            }
            base.OnDestroy();
        }

        // Compose "용량 used / max" from the localized prefix + the VM's capacity string.
        private static string CapacityText(string usedSlashMax)
        {
            string prefix = L(LocCapacityPrefix);
            return string.IsNullOrEmpty(prefix) ? usedSlashMax : $"{prefix} {usedSlashMax}";
        }

        private static string L(string key)
        {
            return LocalizationSettings.StringDatabase.GetLocalizedString(LocTable, key);
        }

        // Localized lookup with a hard-coded fallback (used for move labels whose CommonUI
        // entries may not exist yet, e.g. the no-space toast). CmsLocalization.Get returns the
        // fallback when the entry/table is missing.
        private static string L(string key, string fallback)
        {
            return CmsLocalization.Get(LocTable, key, fallback);
        }

        /// <summary>
        /// Per-panel element + state bundle so the warehouse and ship-hold panels share the
        /// same tab/grid/pad machinery without duplicating it. <see cref="HasItems"/> selects
        /// the panel's source + tabs: warehouse (true) = merged items/facilities with category
        /// tabs; ship hold (false) = the first fleet's cargo under a single 1함대 tab.
        /// </summary>
        private sealed class StoragePanel
        {
            public StrokeFillLabel Title;
            public Label Capacity;
            public VisualElement TabsRow;
            public ScrollView Grid;
            public VisualElement GridInner;
            public bool HasItems;
            public int Columns;

            public readonly List<Button> TabButtons = new List<Button>();
            public int SelectedTabIndex;
            // The real (non-pad) cells for the current tab, in order. Built by BuildItemCells and
            // re-parented into nowrap rows by LayoutRows — kept here so a viewport-resize re-lay
            // reuses the same cell elements (icons + drag handlers intact) instead of rebuilding.
            public readonly List<VisualElement> RealCells = new List<VisualElement>();
            // Number of real (non-pad) cells — drives the row count + empty-slot pad math in LayoutRows.
            public int RealCount;
            // Guards LayoutRows re-entry (rebuilding rows can bubble a layout pass).
            public bool RelayingOut;
            // Cancels in-flight grid icon loads; replaced on every rebuild so a fast tab
            // switch can never assign a stale icon to a reused cell.
            public CancellationTokenSource GridCts;
        }
    }
}
