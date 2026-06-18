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
using FS1.Models;
using FS1.Network.Errors;
using FS1.ViewModels.Storage;
using VContainer;

namespace FS1.Views.Storage
{
    /// <summary>
    /// Warehouse (창고) + ship-hold (선창) popup. The warehouse lists the player's owned
    /// items + facilities (merged by <see cref="StoragePopupViewModel"/>) in an 8-column
    /// grid filtered by category tabs (전체 sentinel + EInventoryCategory). When the first
    /// fleet is docked at the homestead (port 1) the popup also shows the narrower ship-hold
    /// panel to the right; otherwise the warehouse panel shows alone, centered.
    ///
    /// The ship hold lists the first fleet's cargo manifest (via
    /// <see cref="StoragePopupViewModel.BuildShipHoldEntries"/>) in a single non-filtering
    /// 1함대 tab, with capacity = carried amount / cargo cap. No drag yet (item move between
    /// warehouse and ship hold is deferred until the move API exists). Parameterless — opened
    /// via the generic <c>PopupFactory&lt;StoragePopupView&gt;</c>; data is re-read live on
    /// every open, so reopening after a trade buy reflects the new cargo.
    ///
    /// Each warehouse cell's <see cref="ItemIconView"/> gets
    /// <see cref="ItemIconView.EnableTooltip"/>, so pressing it shows the shared
    /// <see cref="ItemTooltip"/> (click-anchored card) automatically.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class StoragePopupView : PopupViewBase
    {
        private const string LocTable = "CommonUI";
        private const string LocStorageTitle = "Loc_Top_Storage";
        private const string LocShipHoldTitle = "Loc_Storage_ShipHold";
        private const string LocAllTab = "Loc_Top_All";
        private const string LocCapacityPrefix = "Loc_Storage_Capacity";
        private const string LocFleet1Tab = "Loc_Storage_Fleet1";
        private const string LocMoveAll = "Loc_Storage_MoveAll";

        private const string StorageIconAddress = "Icon_Facility_Storage";

        // Drag distance (panel px) past which a goods-cell press becomes a move drag. Mirrors
        // ScrollViewDragScroll.DragThreshold (8px) so the two gestures feel identical and a
        // tiny jitter never starts a move. Below the threshold the press is a plain tap (the
        // ItemIconView tooltip still works because ClickEvent doesn't capture the pointer).
        private const float MoveDragThreshold = 8f;

        // Sizes are fixed at the 1920×1080 reference (per UI_TOOLKIT.md); PanelSettings
        // scales for other devices. Square cells use a fixed width=height (UI Toolkit has no
        // aspect-ratio). CellSize/CellMargin MUST match the .storage-popup__cell USS
        // width/height/margin, and the panel widths in storage-popup-view.uss derive from
        // these: panelWidth = columns * (CellSize + 2*CellMargin) + 18*2 padding + 2*2 border
        // (창고 6 → 868px, 선창 5 → 730px). CellMargin is used only for the empty-slot pad math.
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
        private IItemStore itemStore;
        private IFleetStore fleetStore;

        // True while a cargo move request is in flight (between a confirm and the rebuild on
        // success/error). Guards against a second drag/confirm racing the first — the prompt
        // is closed and pointer events are ignored until the response lands.
        private bool moveInFlight;

        // The quantity prompt overlay (built lazily on the panel root, reused across opens).
        // Null until first needed. Shown over the two panels with its own dim backdrop.
        private QuantityPrompt quantityPrompt;

        // Whether OnItemsChanged is subscribed to itemStore.ItemsChanged. Tracked so the
        // subscribe/unsubscribe stays balanced across open/close (the popup is cached + reused).
        private bool itemsChangedSubscribed;

        // Whether OnFleetCargoChanged is subscribed to fleetStore.FleetCargoChanged. Same
        // open/close balance discipline as itemsChangedSubscribed.
        private bool cargoChangedSubscribed;

        private Button warehouseClose;
        private Button shipHoldClose;
        private Button moveAllButton;
        private VisualElement shipHoldPanel;
        private VisualElement warehousePanel;
        private VisualElement warehouseHeaderIcon;
        private bool storageIconLoaded;

        private StoragePanel warehouse;
        private StoragePanel shipHold;

        private bool elementsQueried;

        [Inject]
        public void Construct(
            StoragePopupViewModel viewModel, IItemIconService iconService, IItemStore itemStore,
            IFleetStore fleetStore)
        {
            this.viewModel = viewModel;
            this.iconService = iconService;
            this.itemStore = itemStore;
            this.fleetStore = fleetStore;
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
                ConfigureGrid(warehouse);
                ConfigureGrid(shipHold);
                elementsQueried = true;
            }

            // Rebuild the warehouse grid whenever the inventory changes (a load/unload's
            // ItemDiff lands here too). Subscribed per-open, unsubscribed on close, so the
            // cached popup never holds a live subscription while hidden.
            if (!itemsChangedSubscribed && itemStore != null)
            {
                itemStore.ItemsChanged += OnItemsChanged;
                itemsChangedSubscribed = true;
            }

            // Rebuild the ship-hold (and warehouse) when a cargo move refreshes the fleet cache.
            // The fleet store raises this AFTER updating its cargo (inside PublishL2CResponse), so
            // — unlike the request onSuccess callback, which fires while the store is still stale —
            // the grids here always read the post-move cargo. This is what makes the 선창 grid
            // reflect a load/unload immediately.
            if (!cargoChangedSubscribed && fleetStore != null)
            {
                fleetStore.FleetCargoChanged += OnFleetCargoChanged;
                cargoChangedSubscribed = true;
            }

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
            // The close ✕ sits on the rightmost visible panel header — the ship hold when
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
            // Drop the inventory subscription while the cached popup is hidden (re-added on
            // the next open) — symmetric with the OnPopupOpened subscribe.
            if (itemsChangedSubscribed && itemStore != null)
            {
                itemStore.ItemsChanged -= OnItemsChanged;
                itemsChangedSubscribed = false;
            }
            if (cargoChangedSubscribed && fleetStore != null)
            {
                fleetStore.FleetCargoChanged -= OnFleetCargoChanged;
                cargoChangedSubscribed = false;
            }
            // Hide a half-finished quantity prompt so a re-open starts clean.
            quantityPrompt?.Hide();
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
        }

        // A cargo move (load/unload/unloadAll) refreshed the fleet cache. Rebuild BOTH grids from
        // the now-current stores: the ship-hold (cargo) and the warehouse (whose capacity total
        // also shifts as goods move in/out). Fires only while the popup is open (subscribed per
        // open) and only after FleetStore has applied the move, so the grids never show stale cargo.
        private void OnFleetCargoChanged()
        {
            RebuildBothGrids();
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
            // Re-fill the empty pad cells when the grid viewport resolves / resizes. Cells
            // are a fixed size from USS — this only adjusts how many filler cells show.
            panel.Grid.RegisterCallback<GeometryChangedEvent>(_ => PadGrid(panel));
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

            panel.GridInner.Clear();

            // Warehouse: the merged item/facility list, filtered by the selected category
            // tab. Ship hold: the first fleet's cargo manifest (single 1함대 tab, no filter).
            int realCount = panel.HasItems
                ? BuildItemCells(panel, viewModel.BuildEntries(), applyCategoryFilter: true, ct)
                : BuildItemCells(panel, viewModel.BuildShipHoldEntries(), applyCategoryFilter: false, ct);
            panel.RealCount = realCount;

            // Reset on every rebuild (open, tab switch, locale change) per UI_TOOLKIT §3.
            panel.Grid.scrollOffset = Vector2.zero;
            PadGrid(panel);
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
                // Pressing the icon shows the shared click-anchored tooltip (ClickEvent
                // doesn't capture the pointer, so drag-to-scroll still works).
                icon.EnableTooltip(entry.Name, entry.TypeText, entry.Description);
                cell.Add(icon);
                panel.GridInner.Add(cell);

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

        // Pad the grid with empty slots so it fills the visible rows (or rounds the real
        // items up to a full last row) — purely cosmetic filler. Cells are a fixed size from
        // USS (CellSize), so this only decides HOW MANY filler cells to add for the resolved
        // viewport height. Re-entry guarded because appending cells can bubble a layout pass.
        private void PadGrid(StoragePanel panel)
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
                // Drop stale empty pad cells.
                for (int i = panel.GridInner.childCount - 1; i >= 0; i--)
                {
                    if (panel.GridInner[i].ClassListContains("storage-popup__cell--empty"))
                    {
                        panel.GridInner.RemoveAt(i);
                    }
                }

                // Fill the visible rows (Ceil — a partial bottom row rounds up to a full row).
                float cellOuter = CellSize + 2f * CellMargin;
                int visibleRows = Mathf.Max(1, Mathf.CeilToInt(viewport / cellOuter));
                int baseCells = visibleRows * panel.Columns;
                int target = panel.RealCount <= baseCells
                    ? baseCells
                    : Mathf.CeilToInt(panel.RealCount / (float)panel.Columns) * panel.Columns;

                for (int i = panel.RealCount; i < target; i++)
                {
                    var empty = new VisualElement { pickingMode = PickingMode.Ignore };
                    empty.AddToClassList("storage-popup__cell");
                    empty.AddToClassList("storage-popup__cell--empty");
                    empty.style.backgroundImage = CellGradientBackground();
                    panel.GridInner.Add(empty);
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

        // Attach a pointer-drag gesture to one goods cell. The gesture is a faithful subset of
        // ScrollViewDragScroll's contract (the only in-repo drag precedent):
        //  - touch pointers are skipped entirely (native elastic touch scrolling owns them);
        //  - all state is per-pointer (activePointerId), so a 2nd pointer can't drive it;
        //  - the gesture only "arms" (captures + claims the move) once the pointer travels past
        //    MoveDragThreshold, so a tiny jitter stays a tap (tooltip) and a longer drag below
        //    the threshold still falls through to the ScrollView's own drag-scroll;
        //  - on the move events we DON'T StopPropagation until armed, so the underlying
        //    ScrollViewDragScroll keeps receiving them and scrolling works normally; once armed
        //    we capture + StopPropagation so the grid does not also scroll under the move;
        //  - on release, if armed AND the pointer is over the OPPOSITE panel, we open the
        //    quantity prompt; otherwise it's a no-op (the cell snaps back, nothing moves).
        // fromWarehouse selects the move direction (warehouse cell → load; ship-hold cell →
        // unload). All callbacks register at TrickleDown so the cell sees the pointer before
        // the icon's children, exactly like ScrollViewDragScroll.
        private void RegisterGoodsCellDrag(VisualElement cell, StorageEntryVm entry, bool fromWarehouse)
        {
            Vector2 pointerStart = Vector2.zero;
            bool tracking = false;
            bool armed = false;
            int activePointerId = -1;

            cell.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch)
                {
                    return;
                }
                // A move already in flight (awaiting the server) — ignore new presses so a
                // second move can't race the first.
                if (moveInFlight)
                {
                    return;
                }
                pointerStart = e.position;
                activePointerId = e.pointerId;
                tracking = true;
                armed = false;
            }, TrickleDown.TrickleDown);

            cell.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!tracking || e.pointerId != activePointerId)
                {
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
                }
                // Armed: swallow the move so the grid's ScrollViewDragScroll does not also
                // scroll under the in-progress move gesture.
                e.StopPropagation();
            }, TrickleDown.TrickleDown);

            cell.RegisterCallback<PointerUpEvent>(e =>
            {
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

        // Open the quantity prompt for a move. Computes the max from the VM (load: warehouse
        // stock vs hold room; unload: cargo amount vs warehouse room). Max 0 means there is
        // nothing to move (full hold / empty stock) — toast and abort rather than show an empty
        // prompt. On confirm, fire the matching backend call.
        private void BeginMove(StorageEntryVm entry, bool fromWarehouse)
        {
            if (moveInFlight)
            {
                return;
            }
            int max = fromWarehouse
                ? viewModel.MaxLoad(entry.ItemNo)
                : viewModel.MaxUnload(entry.ItemNo);
            if (max <= 0)
            {
                ToastMsg.Show(L("Loc_Storage_NoSpace", "옮길 수 없습니다"));
                return;
            }

            EnsureQuantityPrompt();
            string title = fromWarehouse
                ? L("Loc_Storage_LoadTitle", "선적할 수량")
                : L("Loc_Storage_UnloadTitle", "하역할 수량");
            quantityPrompt.Show(
                title, entry.Name, max,
                onConfirm: count => ExecuteMove(entry, fromWarehouse, count),
                confirmText: L("Loc_Common_Confirm", "확인"),
                cancelText: L("Loc_Common_Cancel", "취소"));
        }

        // Fire the load/unload request for `count`. The grids are NOT rebuilt in the request
        // callback — the transport invokes onSuccess BEFORE it applies the response to the stores,
        // so a rebuild there would read stale cargo (the original 선창-not-updating bug). Instead
        // the stores raise their own events after applying the move — ItemStore.ItemsChanged
        // (warehouse) and FleetStore.FleetCargoChanged (ship-hold) — which OnItemsChanged /
        // OnFleetCargoChanged handle. On error the framework toasts (EErrorHandle.Toast); we apply
        // NO optimistic UI, so a reject leaves both grids untouched. moveInFlight gates re-entry.
        private void ExecuteMove(StorageEntryVm entry, bool fromWarehouse, int count)
        {
            if (moveInFlight || count <= 0)
            {
                return;
            }
            quantityPrompt?.Hide();
            moveInFlight = true;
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
            finally
            {
                moveInFlight = false;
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
            finally
            {
                moveInFlight = false;
            }
        }

        // 모두 하역 (unload-all) button. Single backend call, mirroring ProductionPopupView's
        // collect-all wiring; the grids refresh via the store events (FleetCargoChanged /
        // ItemsChanged) after the response applies, not from here. async void is the sanctioned
        // signature for a UI event handler (CLIENT_RULE §10.7).
        private async void OnMoveAllClicked()
        {
            if (viewModel == null || moveInFlight)
            {
                return;
            }
            moveInFlight = true;
            try
            {
                await viewModel.UnloadAllCargoAsync();
            }
            catch (Exception e)
            {
                Debug.LogError($"[StoragePopupView] UnloadAllCargo failed: {e}");
            }
            finally
            {
                moveInFlight = false;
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

        // Build the quantity prompt once on the panel root (reused across opens). The popup root
        // (`root`) is the StoragePopup's own UIDocument tree — the prompt overlays the panels
        // with its own dim, so it sits above them and below nothing else in this document.
        private void EnsureQuantityPrompt()
        {
            if (quantityPrompt != null)
            {
                return;
            }
            quantityPrompt = new QuantityPrompt();
            root.Add(quantityPrompt.Root);
        }

        protected override void OnDestroy()
        {
            // Runtime textures are not GC'd — destroy the cell gradient (CLIENT_RULE §12).
            if (cellGradient != null)
            {
                UnityEngine.Object.Destroy(cellGradient);
                cellGradient = null;
            }
            // Defensive: drop the subscriptions if the popup is destroyed while open (OnPopupClosed
            // normally clears them first).
            if (itemsChangedSubscribed && itemStore != null)
            {
                itemStore.ItemsChanged -= OnItemsChanged;
                itemsChangedSubscribed = false;
            }
            if (cargoChangedSubscribed && fleetStore != null)
            {
                fleetStore.FleetCargoChanged -= OnFleetCargoChanged;
                cargoChangedSubscribed = false;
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

        // Localized lookup with a hard-coded fallback (used by the in-code quantity prompt,
        // whose labels may not yet have CommonUI entries). Mirrors MarketBuyPopupView's L(key,
        // fallback) — CmsLocalization.Get returns the fallback when the entry/table is missing.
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
            // Number of real (non-pad) cells currently in the grid — drives the empty-slot
            // pad count in RelayoutGrid.
            public int RealCount;
            // Guards RelayoutGrid re-entry (appending pad cells can bubble a layout pass).
            public bool RelayingOut;
            // Cancels in-flight grid icon loads; replaced on every rebuild so a fast tab
            // switch can never assign a stale icon to a reused cell.
            public CancellationTokenSource GridCts;
        }
    }
}
