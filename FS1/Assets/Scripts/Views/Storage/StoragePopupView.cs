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
    /// Warehouse (창고) popup. Lists the player's owned items + facilities (merged by
    /// <see cref="StoragePopupViewModel"/>) in a 7-column grid, filtered by category
    /// tabs (전체 sentinel + EInventoryCategory). Parameterless — opened via the generic
    /// <c>PopupFactory&lt;StoragePopupView&gt;</c>; data is re-read live on every open.
    /// No 장착/판매 actions (the interaction backend does not exist yet).
    ///
    /// The per-item tooltip is no longer owned here: each cell's <see cref="ItemIconView"/>
    /// gets <see cref="ItemIconView.EnableTooltip"/>, so pressing a cell shows the shared
    /// <see cref="ItemTooltip"/> (click-anchored card) automatically.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class StoragePopupView : PopupViewBase
    {
        private const string LocTable = "CommonUI";
        private const string LocStorageTitle = "Loc_Top_Storage";
        private const string LocAllTab = "Loc_Top_All";

        // Grid geometry (must match storage-popup-view.uss): 7 columns; each cell is
        // 160px tall + 8px margin top/bottom = 176px outer; the grid has 8+16=24px of
        // vertical padding. Used to compute how many empty slots fill one screen.
        private const int GridColumns = 7;
        private const float CellOuterHeight = 176f;
        private const float GridVerticalPadding = 24f;

        private StoragePopupViewModel viewModel;
        private IItemIconService iconService;

        private Label titleLabel;
        private Button closeButton;
        private VisualElement tabsRow;
        private ScrollView grid;
        private VisualElement gridInner;

        private readonly List<Button> tabButtons = new List<Button>();
        private int selectedTabIndex;
        // Bumped on every grid rebuild so a deferred empty-slot pad from a superseded
        // tab/open is dropped instead of polluting the current grid.
        private int gridGeneration;

        // Cancels in-flight grid icon loads. Replaced on every rebuild (open + each tab
        // filter), so a fast tab switch can never assign a stale icon to a reused cell.
        private CancellationTokenSource gridCts;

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
                if (closeButton != null)
                {
                    closeButton.clicked += RequestClose;
                }
                if (grid != null)
                {
                    ScrollViewDragScroll.Enable(grid, ScrollAxis.Vertical);
                    // Hide the scrollbars (drag + wheel still scroll).
                    grid.verticalScrollerVisibility = ScrollerVisibility.Hidden;
                    grid.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                }
                elementsQueried = true;
            }

            if (titleLabel != null)
            {
                titleLabel.text = L(LocStorageTitle);
            }
            RebuildTabs();
            // SelectTab → PopulateGrid rebuilds the grid and resets scrollOffset.
            SelectTab(0);                                // 전체(All) by default
        }

        protected override void OnPopupClosed()
        {
            CancelGridLoads();
            // Dismiss any open tooltip (keyboard/programmatic close doesn't fire the
            // outside-press dismiss; the grid teardown covers tab/list rebuilds).
            ItemTooltip.Hide();
        }

        protected override void OnLocaleChanged()
        {
            // Re-resolve tab labels + item names (CMS text) and the header on a locale
            // switch while the popup is open.
            if (titleLabel != null)
            {
                titleLabel.text = L(LocStorageTitle);
            }
            RebuildTabs();
            SelectTab(selectedTabIndex);
        }

        private void QueryElements()
        {
            titleLabel = root.Q<Label>("storage-popup__title");
            closeButton = root.Q<Button>("storage-popup__close");
            tabsRow = root.Q<VisualElement>("storage-popup__tabs");
            grid = root.Q<ScrollView>("storage-popup__grid");
            gridInner = root.Q<VisualElement>("storage-popup__grid-inner");
        }

        // ── Tabs ──────────────────────────────────────────────────────────────────

        private void RebuildTabs()
        {
            if (tabsRow == null)
            {
                return;
            }
            tabsRow.Clear();
            tabButtons.Clear();

            // Index 0 — the 전체(All) sentinel (a client-only tab, not an enum member).
            Button allTab = CreateTab(L(LocAllTab));
            allTab.clicked += () => SelectTab(0);
            tabsRow.Add(allTab);
            tabButtons.Add(allTab);

            // Indices 1..N — EInventoryCategory tabs (Facility, Goods, Item).
            IReadOnlyList<EInventoryCategory> cats = viewModel.TabCategories;
            for (int i = 0; i < cats.Count; i++)
            {
                int tabIndex = i + 1;
                Button tab = CreateTab(viewModel.CategoryLabel(cats[i]));
                tab.clicked += () => SelectTab(tabIndex);
                tabsRow.Add(tab);
                tabButtons.Add(tab);
            }
        }

        private static Button CreateTab(string label)
        {
            var tab = new Button { text = label };
            tab.AddToClassList("storage-popup__tab");
            return tab;
        }

        // Filter mapping (pinned): tab 0 = all; tab i>=1 = TabCategories[i-1].
        private void SelectTab(int index)
        {
            if (index < 0 || index >= tabButtons.Count)
            {
                index = 0;
            }
            selectedTabIndex = index;

            for (int i = 0; i < tabButtons.Count; i++)
            {
                tabButtons[i].EnableInClassList("storage-popup__tab--selected", i == index);
            }

            PopulateGrid();
        }

        // ── Grid ──────────────────────────────────────────────────────────────────

        private void PopulateGrid()
        {
            if (grid == null || gridInner == null)
            {
                return;
            }

            // Clearing the grid detaches the old icons; if one owned the open tooltip it
            // dismisses itself, but Hide() here keeps it deterministic across tab switches.
            ItemTooltip.Hide();

            CancelGridLoads();
            gridCts = new CancellationTokenSource();
            CancellationToken ct = gridCts.Token;

            gridInner.Clear();
            int generation = ++gridGeneration;

            int realCount = 0;
            List<StorageEntryVm> all = viewModel.BuildEntries();
            foreach (StorageEntryVm entry in all)
            {
                if (selectedTabIndex == 0)
                {
                    // 전체(All) never shows uncategorized (InventoryCategory == None) entries.
                    if (entry.Category == EInventoryCategory.None)
                    {
                        continue;
                    }
                }
                else
                {
                    EInventoryCategory cat = viewModel.TabCategories[selectedTabIndex - 1];
                    if (entry.Category != cat)
                    {
                        continue;
                    }
                }

                StorageEntryVm captured = entry;
                // A plain VisualElement (not a Button): a Button's Clickable captures the
                // pointer on press, which blocks the ScrollView's drag-to-scroll.
                var cell = new VisualElement();
                cell.AddToClassList("storage-popup__cell");

                var icon = new ItemIconView();
                icon.AddToClassList("item-icon--tile");
                icon.Bind(null, entry.Grade, entry.Quantity, entry.EnhanceLevel,
                    showQuantity: true);
                // Pressing the icon shows the shared click-anchored tooltip (ClickEvent
                // doesn't capture the pointer, so drag-to-scroll still works).
                icon.EnableTooltip(entry.Name, entry.TypeText, entry.Description);
                cell.Add(icon);
                gridInner.Add(cell);

                LoadCellIconAsync(icon, captured, ct).Forget();
                realCount++;
            }

            // Reset on every rebuild (open, tab switch, locale change) per UI_TOOLKIT §3.
            grid.scrollOffset = Vector2.zero;
            SchedulePad(realCount, generation);
        }

        // Pad empty slots once the grid's size is actually known. On a re-open layout is
        // already resolved, so pad immediately; on the first open the height is not yet
        // computed, so wait for the grid's first GeometryChangedEvent (reading the height
        // too early would fall back to a guessed row count). The generation guard drops a
        // stale pad if the tab changed before the layout pass.
        private void SchedulePad(int realCount, int generation)
        {
            if (grid == null)
            {
                return;
            }
            if (grid.resolvedStyle.height > 1f)
            {
                if (generation == gridGeneration)
                {
                    PadEmptyCells(realCount);
                }
                return;
            }

            EventCallback<GeometryChangedEvent> cb = null;
            cb = _ =>
            {
                grid.UnregisterCallback(cb);
                if (generation == gridGeneration)
                {
                    PadEmptyCells(realCount);
                }
            };
            grid.RegisterCallback(cb);
        }

        // Append empty slots so the grid never changes height with item count: fill one
        // screen by default, and once the real items overflow a screen, fill only up to
        // the end of the last item's row (round the count up to a full row of columns).
        private void PadEmptyCells(int realCount)
        {
            if (grid == null)
            {
                return;
            }

            float viewport = grid.resolvedStyle.height - GridVerticalPadding;
            int visibleRows = Mathf.Max(1, Mathf.CeilToInt(viewport / CellOuterHeight));
            int baseCells = visibleRows * GridColumns;

            int target = realCount <= baseCells
                ? baseCells
                : Mathf.CeilToInt(realCount / (float)GridColumns) * GridColumns;

            for (int i = realCount; i < target; i++)
            {
                var empty = new VisualElement { pickingMode = PickingMode.Ignore };
                empty.AddToClassList("storage-popup__cell");
                empty.AddToClassList("storage-popup__cell--empty");
                gridInner.Add(empty);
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

        private void CancelGridLoads()
        {
            gridCts?.Cancel();
            gridCts?.Dispose();
            gridCts = null;
        }

        private static string L(string key)
        {
            return LocalizationSettings.StringDatabase.GetLocalizedString(LocTable, key);
        }
    }
}
