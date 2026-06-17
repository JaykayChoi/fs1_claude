using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Popup;
using FS1.Core.UI;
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

        private Button warehouseClose;
        private Button shipHoldClose;
        private Button moveAllButton;
        private VisualElement shipHoldPanel;
        private VisualElement warehouseHeaderIcon;
        private bool storageIconLoaded;

        private StoragePanel warehouse;
        private StoragePanel shipHold;

        private bool elementsQueried;

        [Inject]
        public void Construct(StoragePopupViewModel viewModel, IItemIconService iconService)
        {
            this.viewModel = viewModel;
            this.iconService = iconService;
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
                ConfigureGrid(warehouse);
                ConfigureGrid(shipHold);
                elementsQueried = true;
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
            // Dismiss any open tooltip (programmatic close doesn't fire the outside-press
            // dismiss; the grid teardown covers tab/list rebuilds).
            ItemTooltip.Hide();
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

        protected override void OnDestroy()
        {
            // Runtime textures are not GC'd — destroy the cell gradient (CLIENT_RULE §12).
            if (cellGradient != null)
            {
                UnityEngine.Object.Destroy(cellGradient);
                cellGradient = null;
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
