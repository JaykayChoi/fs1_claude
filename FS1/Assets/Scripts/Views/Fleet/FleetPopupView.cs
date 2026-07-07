using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Popup;
using FS1.Core.Toast;
using FS1.Core.UI;
using FS1.ViewModels.Fleet;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Fleet
{
    /// <summary>
    /// 함대 편성(FleetPopup) build popup. A single framed panel: header (현재 함대 전력 number / title /
    /// close), a 도크·1함대·2함대 tab strip, a two-pane body (left = dock ship list OR a 10-slot fleet
    /// grid with level-gated lock slots, right = ship detail), and an in-place 항해사 선택 (navigator
    /// picker) overlay. Faithful to reference/claude_design/fleet 함대 편성 팝업.dc.html.
    ///
    /// The left pane switches on the active tab: the 도크 tab lists dock ships (id + name + FAKE stat
    /// line + crew pill), the 1함대 tab shows the 10-slot grid (filled / empty / level-locked). The
    /// right detail pane renders the selected ship's FAKE stats + its assigned-navigator roster
    /// (shared <see cref="ItemIconView"/> crew icons) with a 편성 (dock) / 함대에서 제외 (in-fleet)
    /// action, and the ＋ / nav boxes open the picker. The picker overlay lists every ship-assignable
    /// crew with per-crew selected/blocked (승선중) state and a 확인 that composes via
    /// <see cref="FleetPopupViewModel.ConfirmPickerAsync"/> (only with ≥1 crew). The 2함대 tab is a
    /// not-yet-available guard — its click toasts a ConstraintMessage instead of switching.
    ///
    /// Store isolation: this View injects only the ViewModel + the icon service; the ViewModel owns
    /// the stores/backend (CLIENT_RULE §10.2). Data is re-read live on every open; stats + the fleet
    /// power number are FAKE placeholders pending CMS combat columns (Shipyard precedent).
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class FleetPopupView : PopupViewBase
    {
        private FleetPopupViewModel viewModel;
        private IItemIconService iconService;

        // Header.
        private Label powerCaption;
        private Label powerNum;
        private Label powerSuffix;
        private StrokeFillLabel title;
        private Button closeButton;

        // Tabs.
        private Button tabDock;
        private Button tabFleet1;
        private Button tabFleet2;

        // Left pane.
        private StrokeFillLabel leftTitle;
        private Label leftCount;
        private ScrollView leftScroll;
        private VisualElement leftInner;

        // Right detail.
        private ScrollView detailScroll;
        private Label detailEmpty;
        private VisualElement shipBlock;
        private StrokeFillLabel detailName;
        private VisualElement statsRow;
        private StrokeFillLabel navCaption;
        private Label navCount;
        private VisualElement navBoxes;
        private Button assignButton;
        private Button removeButton;

        // Navigator picker overlay.
        private VisualElement navOverlay;
        private VisualElement navBackdrop;
        private StrokeFillLabel navTitle;
        private Label navPanelCount;
        private Button navCloseButton;
        private ScrollView navList;
        private VisualElement navListInner;
        private Button navConfirmButton;

        // Cancels in-flight crew-icon loads; replaced on every rebuild so a fast selection / picker
        // toggle never binds a stale texture to a reused crew box (Shipyard material-icon discipline).
        private CancellationTokenSource iconCts;

        // Whether the per-open VM subscriptions (FleetChanged + the three ReactiveProperties) are
        // live. Kept open/close-balanced (the popup is cached + reused).
        private bool vmSubscribed;

        [Inject]
        public void Construct(FleetPopupViewModel viewModel, IItemIconService iconService)
        {
            this.viewModel = viewModel;
            this.iconService = iconService;
        }

        protected override void OnFirstOpen()
        {
            QueryElements();

            if (closeButton != null)
            {
                closeButton.clicked += RequestClose;
            }
            if (tabDock != null)
            {
                tabDock.clicked += () => viewModel.SetTab(FleetPopupViewModel.FleetTab.Dock);
            }
            if (tabFleet1 != null)
            {
                tabFleet1.clicked += () => viewModel.SetTab(FleetPopupViewModel.FleetTab.Fleet1);
            }
            if (tabFleet2 != null)
            {
                // 2함대 is a not-yet-available guard — toast a ConstraintMessage instead of switching.
                tabFleet2.clicked += OnSecondFleetClicked;
            }
            if (assignButton != null)
            {
                assignButton.clicked += OpenPickerForSelectedGuarded;
            }
            if (removeButton != null)
            {
                removeButton.clicked += OnRemoveClicked;
            }
            if (navBackdrop != null)
            {
                // Overlay backdrop tap closes the picker (matches the reference d.navPicking backdrop).
                navBackdrop.RegisterCallback<ClickEvent>(_ => viewModel.ClosePicker());
            }
            if (navCloseButton != null)
            {
                navCloseButton.clicked += () => viewModel.ClosePicker();
            }
            if (navConfirmButton != null)
            {
                navConfirmButton.clicked += OnConfirmClicked;
            }

            ConfigureScrollView(leftScroll);
            ConfigureScrollView(detailScroll);
            ConfigureScrollView(navList);
            ApplyStaticText();
        }

        protected override void OnPopupOpened()
        {
            // Per-open VM subscriptions (dropped on close so the cached popup holds none while hidden).
            if (!vmSubscribed)
            {
                viewModel.FleetChanged += OnFleetChanged;
                viewModel.CurrentTab.ValueChanged += OnTabChanged;
                viewModel.SelectedShipRaw.ValueChanged += OnSelectionChanged;
                viewModel.PickerOpen.ValueChanged += OnPickerChanged;
                vmSubscribed = true;
            }

            viewModel.BeginObserving();
            RebuildAll();

            // Reset scrollers on (re)open — cached popups persist scrollOffset (UI_TOOLKIT §3).
            if (leftScroll != null)
            {
                leftScroll.scrollOffset = Vector2.zero;
            }
            if (detailScroll != null)
            {
                detailScroll.scrollOffset = Vector2.zero;
            }
        }

        protected override void OnPopupClosed()
        {
            CancelIconLoads();
            if (vmSubscribed)
            {
                viewModel.FleetChanged -= OnFleetChanged;
                viewModel.CurrentTab.ValueChanged -= OnTabChanged;
                viewModel.SelectedShipRaw.ValueChanged -= OnSelectionChanged;
                viewModel.PickerOpen.ValueChanged -= OnPickerChanged;
                vmSubscribed = false;
            }
            viewModel.StopObserving();
        }

        protected override void OnLocaleChanged()
        {
            // Ship + crew names are CMS text — rebuild with the freshly resolved locale while open.
            ApplyStaticText();
            RebuildAll();
        }

        protected override void OnDestroy()
        {
            CancelIconLoads();
            // Defensive: drop subscriptions if destroyed while open (OnPopupClosed normally clears
            // them). Guarded on viewModel in case the popup is torn down before it was constructed.
            if (viewModel != null && vmSubscribed)
            {
                viewModel.FleetChanged -= OnFleetChanged;
                viewModel.CurrentTab.ValueChanged -= OnTabChanged;
                viewModel.SelectedShipRaw.ValueChanged -= OnSelectionChanged;
                viewModel.PickerOpen.ValueChanged -= OnPickerChanged;
                vmSubscribed = false;
                viewModel.StopObserving();
            }
            base.OnDestroy();
        }

        // ── Query + static wiring ────────────────────────────────────────────────────────

        private void QueryElements()
        {
            powerCaption = root.Q<Label>("fleet-popup__power-caption");
            powerNum = root.Q<Label>("fleet-popup__power-num");
            powerSuffix = root.Q<Label>("fleet-popup__power-suffix");
            title = root.Q<StrokeFillLabel>("fleet-popup__title");
            closeButton = root.Q<Button>("fleet-popup__close");

            tabDock = root.Q<Button>("fleet-popup__tab-dock");
            tabFleet1 = root.Q<Button>("fleet-popup__tab-fleet1");
            tabFleet2 = root.Q<Button>("fleet-popup__tab-fleet2");

            leftTitle = root.Q<StrokeFillLabel>("fleet-popup__left-title");
            leftCount = root.Q<Label>("fleet-popup__left-count");
            leftScroll = root.Q<ScrollView>("fleet-popup__left-scroll");
            leftInner = root.Q<VisualElement>("fleet-popup__left-inner");

            detailScroll = root.Q<ScrollView>("fleet-popup__detail-scroll");
            detailEmpty = root.Q<Label>("fleet-popup__detail-empty");
            shipBlock = root.Q<VisualElement>("fleet-popup__ship-block");
            detailName = root.Q<StrokeFillLabel>("fleet-popup__detail-name");
            statsRow = root.Q<VisualElement>("fleet-popup__stats");
            navCaption = root.Q<StrokeFillLabel>("fleet-popup__nav-caption");
            navCount = root.Q<Label>("fleet-popup__nav-count");
            navBoxes = root.Q<VisualElement>("fleet-popup__nav-boxes");
            assignButton = root.Q<Button>("fleet-popup__assign-btn");
            removeButton = root.Q<Button>("fleet-popup__remove-btn");

            navOverlay = root.Q<VisualElement>("fleet-popup__nav-overlay");
            navBackdrop = root.Q<VisualElement>("fleet-popup__nav-backdrop");
            navTitle = root.Q<StrokeFillLabel>("fleet-popup__nav-title");
            navPanelCount = root.Q<Label>("fleet-popup__nav-panel-count");
            navCloseButton = root.Q<Button>("fleet-popup__nav-close");
            navList = root.Q<ScrollView>("fleet-popup__nav-list");
            navListInner = root.Q<VisualElement>("fleet-popup__nav-list-inner");
            navConfirmButton = root.Q<Button>("fleet-popup__nav-confirm");
        }

        private static void ConfigureScrollView(ScrollView view)
        {
            if (view == null)
            {
                return;
            }
            ScrollViewDragScroll.Enable(view, ScrollAxis.Vertical);
            view.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            view.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        }

        // Fill the fixed (non-data) chrome text. Korean literals are placeholders pending a
        // localization pass (this popup has no CommonUI keys yet); they match the reference design.
        private void ApplyStaticText()
        {
            if (title != null)
            {
                title.text = "함대 편성";
            }
            if (powerCaption != null)
            {
                powerCaption.text = "현재 함대 전력";
            }
            if (powerSuffix != null)
            {
                powerSuffix.text = "전투력";
            }
            if (tabDock != null)
            {
                tabDock.text = "도크";
            }
            if (tabFleet1 != null)
            {
                tabFleet1.text = "1함대";
            }
            if (tabFleet2 != null)
            {
                tabFleet2.text = "2함대";
            }
            if (navCaption != null)
            {
                navCaption.text = "항해사";
            }
            if (assignButton != null)
            {
                assignButton.text = "편성";
            }
            if (removeButton != null)
            {
                removeButton.text = "함대에서 제외";
            }
            if (navTitle != null)
            {
                navTitle.text = "항해사 선택";
            }
            if (navConfirmButton != null)
            {
                navConfirmButton.text = "확인";
            }
            if (detailEmpty != null)
            {
                detailEmpty.text = "함선을 선택하세요";
            }
        }

        // ── Rebuild ──────────────────────────────────────────────────────────────────────

        private void RebuildAll()
        {
            // Fresh CTS for this rebuild's crew-icon loads (detail nav boxes + picker rows).
            CancelIconLoads();
            iconCts = new CancellationTokenSource();

            RefreshHeader();
            RefreshTabs();
            RebuildLeftPane();
            RebuildDetail();
            RefreshOverlay();
        }

        private void RefreshHeader()
        {
            if (powerNum != null)
            {
                powerNum.text = viewModel.CurrentFleetPower.ToString("N0");
            }
        }

        private void RefreshTabs()
        {
            FleetPopupViewModel.FleetTab tab = viewModel.CurrentTab.Value;
            SetActive(tabDock, tab == FleetPopupViewModel.FleetTab.Dock);
            SetActive(tabFleet1, tab == FleetPopupViewModel.FleetTab.Fleet1);
            // 2함대 never becomes current — its --active is always off.
            SetActive(tabFleet2, false);
        }

        private static void SetActive(Button tab, bool active)
        {
            if (tab == null)
            {
                return;
            }
            const string activeClass = "fleet-popup__tab--active";
            if (active)
            {
                tab.AddToClassList(activeClass);
            }
            else
            {
                tab.RemoveFromClassList(activeClass);
            }
        }

        private void RebuildLeftPane()
        {
            if (leftInner == null)
            {
                return;
            }
            leftInner.Clear();

            bool isDock = viewModel.CurrentTab.Value == FleetPopupViewModel.FleetTab.Dock;
            const string gridClass = "fleet-popup__slot-grid";
            if (isDock)
            {
                leftInner.RemoveFromClassList(gridClass);
                RebuildDockList();
            }
            else
            {
                leftInner.AddToClassList(gridClass);
                RebuildFleetGrid();
            }
        }

        private void RebuildDockList()
        {
            if (leftTitle != null)
            {
                leftTitle.text = "도크 · 대기 선박";
            }
            List<FleetPopupViewModel.ShipCardVm> ships = viewModel.BuildDockShips();
            if (leftCount != null)
            {
                leftCount.text = $"{ships.Count} 척";
            }

            if (ships.Count == 0)
            {
                var empty = new Label("도크에 대기 중인 선박이 없습니다")
                {
                    pickingMode = PickingMode.Ignore,
                };
                empty.AddToClassList("fleet-popup__empty-hint");
                leftInner.Add(empty);
                return;
            }

            ulong selected = viewModel.SelectedShipRaw.Value;
            foreach (FleetPopupViewModel.ShipCardVm ship in ships)
            {
                leftInner.Add(BuildDockRow(ship, ship.Id.Value == selected));
            }
        }

        private VisualElement BuildDockRow(FleetPopupViewModel.ShipCardVm ship, bool isSelected)
        {
            var row = new VisualElement();
            row.AddToClassList("fleet-popup__dock-row");
            if (isSelected)
            {
                row.AddToClassList("fleet-popup__dock-row--selected");
            }

            var icon = new VisualElement { pickingMode = PickingMode.Ignore };
            icon.AddToClassList("fleet-popup__dock-icon");
            row.Add(icon);

            var text = new VisualElement { pickingMode = PickingMode.Ignore };
            text.AddToClassList("fleet-popup__dock-text");
            var name = new Label(ship.Name) { pickingMode = PickingMode.Ignore };
            name.AddToClassList("fleet-popup__dock-name");
            var line = new Label(ship.StatLine) { pickingMode = PickingMode.Ignore };
            line.AddToClassList("fleet-popup__dock-line");
            text.Add(name);
            text.Add(line);
            row.Add(text);

            if (ship.HasCrew)
            {
                var pill = new Label($"항해사 {ship.CrewCount}") { pickingMode = PickingMode.Ignore };
                pill.AddToClassList("fleet-popup__crew-pill");
                row.Add(pill);
            }

            FleetPopupViewModel.ShipCardVm captured = ship;
            row.RegisterCallback<ClickEvent>(_ => viewModel.Select(captured.Id));
            return row;
        }

        private void RebuildFleetGrid()
        {
            if (leftTitle != null)
            {
                leftTitle.text = "1함대 · 편성 슬롯";
            }
            if (leftCount != null)
            {
                leftCount.text = $"{viewModel.FleetShipCount} / {viewModel.UnlockedSlotCount} 편성";
            }

            ulong selected = viewModel.SelectedShipRaw.Value;
            foreach (FleetPopupViewModel.SlotVm slot in viewModel.BuildFleetSlots())
            {
                leftInner.Add(BuildSlotCell(slot, selected));
            }
        }

        private VisualElement BuildSlotCell(FleetPopupViewModel.SlotVm slot, ulong selectedShip)
        {
            var cell = new VisualElement();
            cell.AddToClassList("fleet-popup__slot");

            var no = new Label(slot.SlotNo.ToString()) { pickingMode = PickingMode.Ignore };
            no.AddToClassList("fleet-popup__slot-no");
            cell.Add(no);

            switch (slot.State)
            {
                case FleetPopupViewModel.SlotVm.SlotState.Filled:
                {
                    cell.AddToClassList("fleet-popup__slot--filled");
                    if (slot.ShipId.Value == selectedShip)
                    {
                        cell.AddToClassList("fleet-popup__slot--selected");
                    }
                    var name = new Label(slot.Name) { pickingMode = PickingMode.Ignore };
                    name.AddToClassList("fleet-popup__slot-name");
                    cell.Add(name);
                    var sub = new Label(slot.CrewCount > 0 ? $"항해사 {slot.CrewCount}" : "항해사 없음")
                    {
                        pickingMode = PickingMode.Ignore,
                    };
                    sub.AddToClassList("fleet-popup__slot-sub");
                    cell.Add(sub);

                    FleetPopupViewModel.SlotVm captured = slot;
                    cell.RegisterCallback<ClickEvent>(_ => viewModel.Select(captured.ShipId));
                    break;
                }
                case FleetPopupViewModel.SlotVm.SlotState.Empty:
                {
                    var plus = new Label("＋") { pickingMode = PickingMode.Ignore };
                    plus.AddToClassList("fleet-popup__slot-plus");
                    cell.Add(plus);
                    var sub = new Label("편성") { pickingMode = PickingMode.Ignore };
                    sub.AddToClassList("fleet-popup__slot-sub");
                    cell.Add(sub);
                    // 편성 an empty slot → jump to the 도크 tab to pick a ship to compose
                    // (matches the reference HTML's empty-slot → dock-picker flow).
                    cell.RegisterCallback<ClickEvent>(
                        _ => viewModel.SetTab(FleetPopupViewModel.FleetTab.Dock));
                    break;
                }
                case FleetPopupViewModel.SlotVm.SlotState.EmptyDisabled:
                {
                    // Unlocked but NOT the active (lowest-empty) compose slot: a dimmed placeholder
                    // with NO ＋ / NO 편성 label and NO click — only the single lowest-empty slot
                    // (SlotState.Empty) is composable, matching the go/localbackend "client only
                    // offers the lowest empty unlocked slot" contract.
                    cell.AddToClassList("fleet-popup__slot--empty-disabled");
                    break;
                }
                default:
                {
                    cell.AddToClassList("fleet-popup__slot--locked");
                    var note = new Label(slot.LockedNote) { pickingMode = PickingMode.Ignore };
                    note.AddToClassList("fleet-popup__slot-lock-note");
                    cell.Add(note);
                    break;
                }
            }
            return cell;
        }

        private void RebuildDetail()
        {
            FleetPopupViewModel.ShipDetailVm detail = viewModel.BuildSelectedDetail();
            bool hasShip = detail != null;

            if (detailEmpty != null)
            {
                detailEmpty.style.display = hasShip ? DisplayStyle.None : DisplayStyle.Flex;
            }
            if (shipBlock != null)
            {
                shipBlock.style.display = hasShip ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (!hasShip)
            {
                return;
            }

            if (detailName != null)
            {
                detailName.text = detail.Name;
            }
            RebuildStats(detail.Stats);
            RebuildNavBoxes(detail);

            if (navCount != null)
            {
                navCount.text = $"{detail.NavSelectedCount} / {detail.NavCapacity}";
            }
            if (assignButton != null)
            {
                assignButton.style.display = detail.InDock ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (removeButton != null)
            {
                removeButton.style.display = detail.InDock ? DisplayStyle.None : DisplayStyle.Flex;
            }
        }

        // Build the 4 FAKE stat tiles (label + value + mini bar). Bar width = Percent(stat percent).
        private void RebuildStats(IReadOnlyList<FleetPopupViewModel.StatVm> stats)
        {
            if (statsRow == null)
            {
                return;
            }
            statsRow.Clear();
            foreach (FleetPopupViewModel.StatVm stat in stats)
            {
                var tile = new VisualElement { pickingMode = PickingMode.Ignore };
                tile.AddToClassList("fleet-popup__stat");

                var head = new VisualElement { pickingMode = PickingMode.Ignore };
                head.AddToClassList("fleet-popup__stat-head");
                var label = new Label(stat.Label) { pickingMode = PickingMode.Ignore };
                label.AddToClassList("fleet-popup__stat-label");
                var value = new Label(stat.DisplayValue) { pickingMode = PickingMode.Ignore };
                value.AddToClassList("fleet-popup__stat-value");
                head.Add(label);
                head.Add(value);
                tile.Add(head);

                var barWrap = new VisualElement { pickingMode = PickingMode.Ignore };
                barWrap.AddToClassList("fleet-popup__stat-bar-wrap");
                var bar = new VisualElement { pickingMode = PickingMode.Ignore };
                bar.AddToClassList("fleet-popup__stat-bar");
                bar.style.width = Length.Percent(stat.Percent);
                barWrap.Add(bar);
                tile.Add(barWrap);

                statsRow.Add(tile);
            }
        }

        // Build the assigned-navigator boxes (crew icons) + the ＋ add box. Both open the picker for
        // the selected ship. Crew icons load async under the per-rebuild CTS.
        private void RebuildNavBoxes(FleetPopupViewModel.ShipDetailVm detail)
        {
            if (navBoxes == null)
            {
                return;
            }
            navBoxes.Clear();
            CancellationToken ct = iconCts.Token;

            foreach (FleetPopupViewModel.NavBoxVm nav in detail.NavRoster)
            {
                var box = new VisualElement();
                box.AddToClassList("fleet-popup__nav-box");
                var icon = new ItemIconView { pickingMode = PickingMode.Ignore };
                icon.AddToClassList("fleet-popup__nav-box-icon");
                icon.Bind(null, nav.Grade, 0, 0, showQuantity: false);
                box.Add(icon);
                box.RegisterCallback<ClickEvent>(_ => OpenPickerForSelectedGuarded());
                navBoxes.Add(box);
                LoadCrewIconAsync(icon, nav.IconAddress, nav.Grade, ct).Forget();
            }

            if (detail.CanAddNav)
            {
                var add = new VisualElement();
                add.AddToClassList("fleet-popup__nav-add");
                var plus = new Label("＋") { pickingMode = PickingMode.Ignore };
                plus.AddToClassList("fleet-popup__nav-add-plus");
                add.Add(plus);
                add.RegisterCallback<ClickEvent>(_ => OpenPickerForSelectedGuarded());
                navBoxes.Add(add);
            }
        }

        // ── Navigator picker overlay ─────────────────────────────────────────────────────

        private void RefreshOverlay()
        {
            bool open = viewModel.PickerOpen.Value;
            if (navOverlay != null)
            {
                navOverlay.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (!open)
            {
                return;
            }

            if (navPanelCount != null)
            {
                navPanelCount.text = $"{viewModel.PickerSelectedCount} / {viewModel.PickerCapacity} 배치";
            }
            RebuildNavList();
            if (navList != null)
            {
                navList.scrollOffset = Vector2.zero;
            }
        }

        private void RebuildNavList()
        {
            if (navListInner == null)
            {
                return;
            }
            navListInner.Clear();
            CancellationToken ct = iconCts.Token;

            foreach (FleetPopupViewModel.NavOptionVm nav in viewModel.BuildNavOptions())
            {
                navListInner.Add(BuildNavRow(nav, ct));
            }
        }

        private VisualElement BuildNavRow(FleetPopupViewModel.NavOptionVm nav, CancellationToken ct)
        {
            var row = new VisualElement();
            row.AddToClassList("fleet-popup__nav-row");
            if (nav.Selected)
            {
                row.AddToClassList("fleet-popup__nav-row--selected");
            }
            // Dim a crew that cannot be added (aboard another ship, or capacity reached and not
            // already selected here) so "unavailable" reads at a glance.
            else if (!nav.Selectable)
            {
                row.AddToClassList("fleet-popup__nav-row--dim");
            }

            var iconBox = new VisualElement { pickingMode = PickingMode.Ignore };
            iconBox.AddToClassList("fleet-popup__nav-row-icon-box");
            var icon = new ItemIconView { pickingMode = PickingMode.Ignore };
            icon.AddToClassList("fleet-popup__nav-row-icon");
            icon.Bind(null, nav.Grade, 0, 0, showQuantity: false);
            iconBox.Add(icon);
            row.Add(iconBox);
            LoadCrewIconAsync(icon, nav.IconAddress, nav.Grade, ct).Forget();

            var text = new VisualElement { pickingMode = PickingMode.Ignore };
            text.AddToClassList("fleet-popup__nav-row-text");
            var name = new Label(nav.Name) { pickingMode = PickingMode.Ignore };
            name.AddToClassList("fleet-popup__nav-row-name");
            text.Add(name);
            if (nav.OnAnotherShip)
            {
                var marker = new Label($"{nav.OtherShipName} 승선중") { pickingMode = PickingMode.Ignore };
                marker.AddToClassList("fleet-popup__nav-row-marker");
                text.Add(marker);
            }
            row.Add(text);

            var check = new VisualElement { pickingMode = PickingMode.Ignore };
            check.AddToClassList("fleet-popup__nav-check");
            if (!nav.Selected)
            {
                check.AddToClassList("fleet-popup__nav-check--empty");
            }
            row.Add(check);

            FleetPopupViewModel.NavOptionVm captured = nav;
            // ToggleCrew self-guards (deselect always works; select is blocked when on another ship or
            // at capacity), so wiring every row is safe — a blocked tap is a no-op.
            row.RegisterCallback<ClickEvent>(_ => OnCrewToggled(captured.No));
            return row;
        }

        // ── Event handlers ───────────────────────────────────────────────────────────────

        private void OnFleetChanged()
        {
            RebuildAll();
        }

        private void OnTabChanged(FleetPopupViewModel.FleetTab _)
        {
            RefreshTabs();
            RebuildLeftPane();
            RebuildDetail();
        }

        private void OnSelectionChanged(ulong _)
        {
            RebuildLeftPane();
            RebuildDetail();
        }

        private void OnPickerChanged(bool _)
        {
            RefreshOverlay();
        }

        private void OnCrewToggled(CrewNo crewNo)
        {
            viewModel.ToggleCrew(crewNo);
            // Re-read the picker after a toggle (selection marks + running count).
            RefreshOverlay();
        }

        private void OnSecondFleetClicked()
        {
            ToastMsg.Show(
                CmsLocalization.Get(
                    "ConstraintMessage", FleetPopupViewModel.SecondFleetBlockKey,
                    "아직 구현되지 않은 기능입니다"),
                3f);
        }

        // Open the navigator picker unless composing the selected dock ship into the fleet would
        // exceed its unlocked slots — then toast the ConstraintMessage instead of opening (the
        // pre-flight guard for the go/localbackend FleetSlotLocked reject). The guard is a no-op for
        // an in-fleet ship (roster edit consumes no new slot), so all picker-open sites route here.
        private void OpenPickerForSelectedGuarded()
        {
            // Any fleet-composition change requires the 1함대 be moored at the settlement (정착지).
            if (ToastFleetChangeBlocked())
            {
                return;
            }
            string blockKey = viewModel.TryGetComposeBlockKey();
            if (blockKey != null)
            {
                ToastMsg.Show(
                    CmsLocalization.Get(
                        "ConstraintMessage", blockKey, "함대에 빈 편성 슬롯이 없습니다"),
                    3f);
                return;
            }
            viewModel.OpenPickerForSelected();
        }

        // Toasts + returns true when the 1함대 is not moored at the settlement, so a fleet-change
        // button (compose / crew edit / 함대에서 제외) must not proceed. Shared by every such button.
        private bool ToastFleetChangeBlocked()
        {
            string dockBlockKey = viewModel.TryGetFleetChangeBlockKey();
            if (dockBlockKey == null)
            {
                return false;
            }
            ToastMsg.Show(
                CmsLocalization.Get(
                    "ConstraintMessage", dockBlockKey,
                    "정착지에 정박된 함대만 편성을 변경할 수 있습니다."),
                3f);
            return true;
        }

        private async void OnRemoveClicked()
        {
            if (viewModel == null)
            {
                return;
            }
            // Removing a ship from the fleet is a composition change — same 정착지 dock guard.
            if (ToastFleetChangeBlocked())
            {
                return;
            }
            try
            {
                await viewModel.RemoveSelectedFromFleetAsync();
            }
            catch (Exception e)
            {
                Debug.LogError($"[FleetPopupView] Remove failed: {e}");
            }
        }

        private async void OnConfirmClicked()
        {
            if (viewModel == null)
            {
                return;
            }
            try
            {
                await viewModel.ConfirmPickerAsync();
            }
            catch (Exception e)
            {
                Debug.LogError($"[FleetPopupView] Confirm failed: {e}");
            }
        }

        private async UniTaskVoid LoadCrewIconAsync(
            ItemIconView icon, string address, EItemGrade grade, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(address))
            {
                return;
            }
            Texture2D tex;
            try
            {
                tex = await iconService.LoadIconAsync(address, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (ct.IsCancellationRequested || tex == null)
            {
                return;
            }
            icon.Bind(tex, grade, 0, 0, showQuantity: false);
        }

        private void CancelIconLoads()
        {
            iconCts?.Cancel();
            iconCts?.Dispose();
            iconCts = null;
        }
    }
}
