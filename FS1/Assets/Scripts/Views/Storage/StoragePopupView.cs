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
    /// tabs (전체 sentinel + EInventoryCategory), and shows a read-only tooltip on
    /// selection. Parameterless — opened via the generic
    /// <c>PopupFactory&lt;StoragePopupView&gt;</c>; data is re-read live on every open.
    /// No 장착/판매 actions (the interaction backend does not exist yet).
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

        // Tooltip geometry (must match storage-popup-view.uss): 320px wide, a small gap
        // between the click point and the anchored corner, and a 14px diamond arrow.
        private const float TooltipWidth = 320f;
        private const float TooltipGap = 6f;
        private const float ArrowSize = 14f;

        private StoragePopupViewModel viewModel;
        private IItemIconService iconService;

        private Label titleLabel;
        private Button closeButton;
        private VisualElement tabsRow;
        private ScrollView grid;
        private VisualElement gridInner;

        private VisualElement tooltip;
        private ItemIconView tooltipIcon;
        private Label tooltipName;
        private Label tooltipType;
        private Label tooltipDesc;
        private VisualElement tooltipArrow;

        private readonly List<Button> tabButtons = new List<Button>();
        private int selectedTabIndex;
        private VisualElement selectedCell;
        // Last tooltip height the positioning ran against. The tooltip's real height is
        // only known after layout, so positioning re-runs when the height changes (and is
        // skipped otherwise to avoid a reposition→geometry→reposition loop).
        private float lastTooltipHeight = -1f;
        // The exact pointer position (panel/world coords) of the click that opened the
        // tooltip. The tooltip's corner anchors here — not the item center — so the arrow
        // sits where the user actually tapped. Kept for the height-driven re-position.
        private Vector2 lastClickWorldPos;
        // Bumped on every grid rebuild so a deferred empty-slot pad from a superseded
        // tab/open is dropped instead of polluting the current grid.
        private int gridGeneration;

        // Cancels in-flight grid icon loads. Replaced on every rebuild (open + each tab
        // filter), so a fast tab switch can never assign a stale icon to a reused cell.
        private CancellationTokenSource gridCts;
        // Cancels the tooltip icon load (a new selection supersedes the previous).
        private CancellationTokenSource tooltipCts;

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
                BuildTooltipIcon();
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
                // Clicking the tooltip must not bubble to the backdrop and close the popup.
                if (tooltip != null)
                {
                    tooltip.RegisterCallback<ClickEvent>(e => e.StopPropagation());
                    // Re-position once the tooltip's real height is known (content-driven).
                    tooltip.RegisterCallback<GeometryChangedEvent>(OnTooltipGeometryChanged);
                }
                // A press anywhere in the panel that is not on the tooltip closes the
                // tooltip. Registered in the capture (trickle-down) phase so it runs
                // before the grid's drag-scroll manipulator can consume the press —
                // otherwise pressing on the scrollable grid area would not close it.
                // PointerDown fires before a cell's click, so tapping another cell closes
                // the old tooltip first and then the cell's click opens the new one.
                if (panel != null)
                {
                    panel.RegisterCallback<PointerDownEvent>(
                        OnPanelPointerDown, TrickleDown.TrickleDown);
                }
                elementsQueried = true;
            }

            if (titleLabel != null)
            {
                titleLabel.text = L(LocStorageTitle);
            }
            RebuildTabs();
            HideTooltip();
            // SelectTab → PopulateGrid rebuilds the grid and resets scrollOffset, so no
            // separate reset is needed here.
            SelectTab(0);                                // 전체(All) by default
        }

        protected override void OnPopupClosed()
        {
            CancelGridLoads();
            tooltipCts?.Cancel();
            HideTooltip();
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

            tooltip = root.Q<VisualElement>("storage-popup__tooltip");
            tooltipName = root.Q<Label>("storage-popup__tooltip-name");
            tooltipType = root.Q<Label>("storage-popup__tooltip-type");
            tooltipDesc = root.Q<Label>("storage-popup__tooltip-desc");
            tooltipArrow = root.Q<VisualElement>("storage-popup__tooltip-arrow");
        }

        // The tooltip header icon reuses the shared ItemIconView (rarity border) inside
        // the fixed 60px slot. Built once; re-bound per selection.
        private void BuildTooltipIcon()
        {
            VisualElement slot = root.Q<VisualElement>("storage-popup__tooltip-icon");
            if (slot == null)
            {
                return;
            }
            tooltipIcon = new ItemIconView();
            tooltipIcon.AddToClassList("item-icon--tile");
            slot.Add(tooltipIcon);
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

            HideTooltip();
            PopulateGrid();
        }

        // ── Grid ──────────────────────────────────────────────────────────────────

        private void PopulateGrid()
        {
            if (grid == null || gridInner == null)
            {
                return;
            }

            CancelGridLoads();
            gridCts = new CancellationTokenSource();
            CancellationToken ct = gridCts.Token;

            gridInner.Clear();
            selectedCell = null;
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
                // pointer on press, which blocks the ScrollView's drag-to-scroll. ClickEvent
                // still fires on a tap (and not during a drag), so tap-to-select works while
                // drag scrolls — same behavior as the other scroll boxes.
                var cell = new VisualElement();
                cell.AddToClassList("storage-popup__cell");

                var icon = new ItemIconView();
                icon.AddToClassList("item-icon--tile");
                icon.Bind(null, entry.Grade, entry.Quantity, entry.EnhanceLevel,
                    showQuantity: true);
                cell.Add(icon);

                cell.RegisterCallback<ClickEvent>(
                    evt => OnCellClicked(captured, cell, evt.position));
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

            // Rows that fit the grid viewport, rounded UP so the last partial row is
            // filled (no empty gap at the bottom). SchedulePad only calls this once the
            // height is resolved, so the viewport value is real.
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

        // ── Tooltip ─────────────────────────────────────────────────────────────────

        private void OnCellClicked(StorageEntryVm entry, VisualElement cell, Vector2 clickWorldPos)
        {
            if (selectedCell != null)
            {
                selectedCell.RemoveFromClassList("storage-popup__cell--selected");
            }
            selectedCell = cell;
            selectedCell.AddToClassList("storage-popup__cell--selected");

            ShowTooltip(entry, clickWorldPos);
        }

        private void ShowTooltip(StorageEntryVm entry, Vector2 clickWorldPos)
        {
            if (tooltip == null)
            {
                return;
            }

            if (tooltipName != null)
            {
                tooltipName.text = entry.Name;
            }
            if (tooltipType != null)
            {
                tooltipType.text = entry.TypeText;
            }
            if (tooltipDesc != null)
            {
                bool hasDesc = !string.IsNullOrEmpty(entry.Description);
                tooltipDesc.style.display = hasDesc ? DisplayStyle.Flex : DisplayStyle.None;
                if (hasDesc)
                {
                    tooltipDesc.text = entry.Description;
                }
            }

            // Tooltip icon: rarity border immediately, texture once loaded.
            if (tooltipIcon != null)
            {
                tooltipIcon.Bind(null, entry.Grade, entry.Quantity, entry.EnhanceLevel,
                    showQuantity: false);
                tooltipCts?.Cancel();
                tooltipCts?.Dispose();
                tooltipCts = new CancellationTokenSource();
                LoadTooltipIconAsync(entry, tooltipCts.Token).Forget();
            }

            lastClickWorldPos = clickWorldPos;
            lastTooltipHeight = -1f;                  // force a re-position once height resolves
            tooltip.RemoveFromClassList("hidden");
            PositionTooltip(clickWorldPos);
        }

        private async UniTaskVoid LoadTooltipIconAsync(StorageEntryVm entry, CancellationToken ct)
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
            if (ct.IsCancellationRequested || tex == null || tooltipIcon == null)
            {
                return;
            }
            tooltipIcon.Bind(tex, entry.Grade, entry.Quantity, entry.EnhanceLevel,
                showQuantity: false);
        }

        // Anchor the tooltip's corner at the exact point the user clicked, and extend the
        // card toward screen center so it stays on-screen: a click in the top half drops
        // the card below the point, the bottom half lifts it above; the left half extends
        // it right, the right half extends it left. The arrow (꼭지점) sits at that corner,
        // its tip pointing back at the click. Coordinates are panel-local (the tooltip is a
        // direct child of the panel).
        private void PositionTooltip(Vector2 clickWorldPos)
        {
            VisualElement parent = tooltip.parent;
            if (parent == null)
            {
                return;
            }

            Vector2 p = parent.WorldToLocal(clickWorldPos);   // the anchor point
            float panelWidth = parent.layout.width;
            float panelHeight = parent.layout.height;
            float tooltipHeight = tooltip.resolvedStyle.height > 1f
                ? tooltip.resolvedStyle.height
                : 200f;

            bool clickLeftHalf = p.x < panelWidth * 0.5f;
            bool clickTopHalf = p.y < panelHeight * 0.5f;

            // The chosen corner of the card sits at the click point (plus a small gap for
            // the arrow); the rest of the card extends away from it.
            float left = clickLeftHalf ? p.x : p.x - TooltipWidth;
            float top = clickTopHalf ? p.y + TooltipGap : p.y - tooltipHeight - TooltipGap;

            left = Mathf.Clamp(left, 8f, Mathf.Max(8f, panelWidth - TooltipWidth - 8f));
            top = Mathf.Clamp(top, 8f, Mathf.Max(8f, panelHeight - tooltipHeight - 8f));

            tooltip.style.left = left;
            tooltip.style.top = top;

            PositionArrow(p, left, clickTopHalf, tooltipHeight);
        }

        // Place the diamond arrow so its tip lines up with the click point: x follows the
        // click (clamped to stay on the card edge), y on the card's near edge pointing
        // toward the click.
        private void PositionArrow(Vector2 clickLocal, float tooltipLeft, bool clickTopHalf, float tooltipHeight)
        {
            if (tooltipArrow == null)
            {
                return;
            }
            tooltipArrow.style.display = DisplayStyle.Flex;
            float ax = Mathf.Clamp(
                clickLocal.x - tooltipLeft - ArrowSize * 0.5f,
                -ArrowSize * 0.5f,
                TooltipWidth - ArrowSize * 0.5f);
            tooltipArrow.style.left = ax;
            tooltipArrow.style.top = clickTopHalf
                ? -(ArrowSize * 0.5f)                    // top edge → tip points up
                : tooltipHeight - ArrowSize * 0.5f;      // bottom edge → tip points down
        }

        // The tooltip's height is only known after layout; re-position against the stored
        // click point when it changes (guarded so re-positioning doesn't re-trigger itself).
        private void OnTooltipGeometryChanged(GeometryChangedEvent e)
        {
            if (tooltip == null || tooltip.ClassListContains("hidden"))
            {
                return;
            }
            float h = tooltip.resolvedStyle.height;
            if (Mathf.Abs(h - lastTooltipHeight) < 0.5f)
            {
                return;
            }
            lastTooltipHeight = h;
            PositionTooltip(lastClickWorldPos);
        }

        private void HideTooltip()
        {
            if (tooltip != null && !tooltip.ClassListContains("hidden"))
            {
                tooltip.AddToClassList("hidden");
            }
            if (selectedCell != null)
            {
                selectedCell.RemoveFromClassList("storage-popup__cell--selected");
                selectedCell = null;
            }
        }

        // Closes the tooltip when the press lands anywhere in the panel that is not the
        // tooltip itself. PointerDown fires before a cell's click, so tapping another cell
        // closes the old tooltip first, then the cell's click opens the new one.
        private void OnPanelPointerDown(PointerDownEvent e)
        {
            if (tooltip == null || tooltip.ClassListContains("hidden"))
            {
                return;
            }
            VisualElement target = e.target as VisualElement;
            if (target != null && (target == tooltip || tooltip.Contains(target)))
            {
                return;
            }
            HideTooltip();
        }

        private static string L(string key)
        {
            return LocalizationSettings.StringDatabase.GetLocalizedString(LocTable, key);
        }

    }
}
