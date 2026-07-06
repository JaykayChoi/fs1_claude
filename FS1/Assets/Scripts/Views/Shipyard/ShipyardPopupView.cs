using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core;
using FS1.Core.Assets;
using FS1.Core.Popup;
using FS1.Core.UI;
using FS1.Core.Utility;
using FS1.ViewModels.Shipyard;
using VContainer;

namespace FS1.Views.Shipyard
{
    /// <summary>
    /// 조선소(Shipyard) build popup. A single framed panel: header (shipyard LV + exp bar / title /
    /// close), a two-pane body (left ship catalog, right ship detail), and a three-state footer
    /// (idle build CTA / building progress / done confirm). Faithful to
    /// reference/claude_design/shipyard 조선소 팝업.dc.html.
    ///
    /// The catalog lists every <see cref="ShipyardPopupViewModel.BuildShipList"/> entry (name +
    /// required-level chip OR 건조 중 text + lock overlay), the detail pane renders the selected
    /// ship's FAKE stats + art placeholder plus its real 필요 자원 (material) and 획득 (reward) cells
    /// (shared <see cref="ItemIconView"/>), and the footer drives the shipyard build state machine
    /// with a ~100ms progress ticker.
    ///
    /// Store isolation: this View injects only the ViewModel + the icon service; the ViewModel owns
    /// the stores/backend (CLIENT_RULE §10.2). Parameterless — opened via the self-gating
    /// <c>ShipyardPopupFactory</c>; data is re-read live on every open.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class ShipyardPopupView : PopupViewBase
    {
        private ShipyardPopupViewModel viewModel;
        private IItemIconService iconService;

        // Header.
        private Label lvNum;
        private StrokeFillLabel expCaption;
        private VisualElement expBar;
        private Label expLabel;
        private StrokeFillLabel title;
        private Button closeButton;

        // Catalog.
        private ScrollView shipList;
        private VisualElement shipListInner;

        // Detail.
        private ScrollView detailScroll;
        private Label artHint;
        private StrokeFillLabel detailName;
        private VisualElement statsRow;
        private StrokeFillLabel materialsCaption;
        private VisualElement materialsRow;
        private StrokeFillLabel rewardsCaption;
        private VisualElement rewardsRow;

        // Footer state blocks + their fields.
        private VisualElement footerIdle;
        private VisualElement footerBuilding;
        private VisualElement footerDone;
        private Label idleNote;
        private Button buildButton;
        private Label buildingName;
        private VisualElement buildBar;
        private Label buildRemain;
        private Label doneMsg;
        private Button confirmButton;

        // The ~100ms footer/progress ticker, created once on the cached popup's stable root and
        // resumed per open (re-creating per open would stack paused items — ProductionPopupView
        // precedent). Drives the build progress bar and the building→done flip.
        private IVisualElementScheduledItem progressTick;

        // Cancels in-flight material-icon loads; replaced on every detail rebuild so a fast
        // selection/inventory change never binds a stale texture to a reused material cell.
        private CancellationTokenSource materialIconCts;

        // Same per-rebuild cancellation discipline for the 획득 reward-icon loads (the exp cell's
        // async icon), kept separate from materialIconCts so neither rebuild can leak the other.
        private CancellationTokenSource rewardIconCts;

        // Whether OnShipyardChanged is subscribed to the VM event. Kept open/close-balanced (the
        // popup is cached + reused).
        private bool shipyardChangedSubscribed;
        // Whether OnSelectionChanged is subscribed to the VM event. Same balance discipline.
        private bool selectionChangedSubscribed;

        private bool elementsQueried;

        [Inject]
        public void Construct(ShipyardPopupViewModel viewModel, IItemIconService iconService)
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
                if (buildButton != null)
                {
                    // 건조 시작 — start the selected ship's build. Wired once on the stable button;
                    // per-state enable/label is done by RefreshFooter each open/tick.
                    buildButton.clicked += OnBuildClicked;
                }
                if (confirmButton != null)
                {
                    // 확인 — collect the finished build. Wired once; shown only in the done footer.
                    confirmButton.clicked += OnCollectClicked;
                }
                ConfigureScrollView(shipList);
                ConfigureScrollView(detailScroll);
                ApplyStaticText();
                elementsQueried = true;
            }

            // Per-open VM-event subscriptions (dropped on close so the cached popup holds none while
            // hidden). Subscribe to the VM's events, never the stores directly (CLIENT_RULE §10.2).
            if (!shipyardChangedSubscribed)
            {
                viewModel.ShipyardChanged += OnShipyardChanged;
                shipyardChangedSubscribed = true;
            }
            if (!selectionChangedSubscribed)
            {
                viewModel.SelectionChanged += OnSelectionChanged;
                selectionChangedSubscribed = true;
            }

            // Drive the VM's store observation with the popup's open/close lifecycle.
            viewModel.BeginObserving();

            // Default the selection to the first ship on a fresh open (before subscribing above would
            // have fired a premature partial rebuild; here the Select happens after BeginObserving and
            // the guarded subscribe, so its SelectionChanged is handled uniformly). EnsureSelection is
            // a no-op when a valid ship is already selected (reopen keeps the last selection).
            EnsureSelection();

            RebuildAll();
            StartProgressTick();

            // Reset both scrollers on (re)open — cached popups persist scrollOffset (UI_TOOLKIT §3).
            if (shipList != null)
            {
                shipList.scrollOffset = Vector2.zero;
            }
            if (detailScroll != null)
            {
                detailScroll.scrollOffset = Vector2.zero;
            }
        }

        protected override void OnPopupClosed()
        {
            StopProgressTick();
            CancelMaterialIconLoads();
            CancelRewardIconLoads();
            if (shipyardChangedSubscribed)
            {
                viewModel.ShipyardChanged -= OnShipyardChanged;
                shipyardChangedSubscribed = false;
            }
            if (selectionChangedSubscribed)
            {
                viewModel.SelectionChanged -= OnSelectionChanged;
                selectionChangedSubscribed = false;
            }
            viewModel.StopObserving();
        }

        protected override void OnLocaleChanged()
        {
            // Ship + item names are CMS text — rebuild everything with the freshly resolved locale
            // while the popup is open. Static labels are re-applied too (cheap).
            ApplyStaticText();
            RebuildAll();
        }

        protected override void OnDestroy()
        {
            StopProgressTick();
            CancelMaterialIconLoads();
            CancelRewardIconLoads();
            // Defensive: drop subscriptions if destroyed while open (OnPopupClosed normally clears
            // them). Guarded on viewModel in case the popup is torn down before it was constructed.
            if (viewModel != null)
            {
                if (shipyardChangedSubscribed)
                {
                    viewModel.ShipyardChanged -= OnShipyardChanged;
                    shipyardChangedSubscribed = false;
                }
                if (selectionChangedSubscribed)
                {
                    viewModel.SelectionChanged -= OnSelectionChanged;
                    selectionChangedSubscribed = false;
                }
                viewModel.StopObserving();
            }
            base.OnDestroy();
        }

        // ── Query + static wiring ────────────────────────────────────────────────────────

        private void QueryElements()
        {
            lvNum = root.Q<Label>("shipyard-popup__lv-num");
            expCaption = root.Q<StrokeFillLabel>("shipyard-popup__exp-caption");
            expBar = root.Q<VisualElement>("shipyard-popup__exp-bar");
            expLabel = root.Q<Label>("shipyard-popup__exp-label");
            title = root.Q<StrokeFillLabel>("shipyard-popup__title");
            closeButton = root.Q<Button>("shipyard-popup__close");

            shipList = root.Q<ScrollView>("shipyard-popup__ship-list");
            shipListInner = root.Q<VisualElement>("shipyard-popup__ship-list-inner");

            detailScroll = root.Q<ScrollView>("shipyard-popup__detail-scroll");
            artHint = root.Q<Label>("shipyard-popup__art-hint");
            detailName = root.Q<StrokeFillLabel>("shipyard-popup__detail-name");
            statsRow = root.Q<VisualElement>("shipyard-popup__stats");
            materialsCaption = root.Q<StrokeFillLabel>("shipyard-popup__materials-caption");
            materialsRow = root.Q<VisualElement>("shipyard-popup__materials");
            rewardsCaption = root.Q<StrokeFillLabel>("shipyard-popup__rewards-caption");
            rewardsRow = root.Q<VisualElement>("shipyard-popup__rewards");

            footerIdle = root.Q<VisualElement>("shipyard-popup__footer-idle");
            footerBuilding = root.Q<VisualElement>("shipyard-popup__footer-building");
            footerDone = root.Q<VisualElement>("shipyard-popup__footer-done");
            idleNote = root.Q<Label>("shipyard-popup__idle-note");
            buildButton = root.Q<Button>("shipyard-popup__build-btn");
            buildingName = root.Q<Label>("shipyard-popup__building-name");
            buildBar = root.Q<VisualElement>("shipyard-popup__build-bar");
            buildRemain = root.Q<Label>("shipyard-popup__build-remain");
            doneMsg = root.Q<Label>("shipyard-popup__done-msg");
            confirmButton = root.Q<Button>("shipyard-popup__confirm-btn");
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
                title.text = "조선소";
            }
            if (expCaption != null)
            {
                expCaption.text = "조선소 경험치";
            }
            if (materialsCaption != null)
            {
                materialsCaption.text = "필요 자원";
            }
            if (rewardsCaption != null)
            {
                rewardsCaption.text = "획득";
            }
            if (artHint != null)
            {
                artHint.text = "함선 일러스트\n(준비 중)";
            }
            if (buildButton != null)
            {
                buildButton.text = "건조 시작";
            }
            if (confirmButton != null)
            {
                confirmButton.text = "확인";
            }
            if (doneMsg != null)
            {
                doneMsg.text = "건조 완료! 새 함선이 함대에 합류했습니다.";
            }
        }

        // ── Rebuild ──────────────────────────────────────────────────────────────────────

        private void RebuildAll()
        {
            RefreshHeader();
            RebuildShipList();
            RebuildDetail();
            RefreshFooter();
        }

        // Select the first catalog ship when nothing valid is selected yet (fresh open). A reopen
        // keeps the previous selection (HasSelection is true).
        private void EnsureSelection()
        {
            if (viewModel.HasSelection)
            {
                return;
            }
            List<ShipyardPopupViewModel.ShipListEntryVm> ships = viewModel.BuildShipList();
            if (ships.Count > 0)
            {
                viewModel.Select(ships[0].ShipNo);
            }
        }

        private void RefreshHeader()
        {
            if (lvNum != null)
            {
                lvNum.text = viewModel.ShipyardLevel.ToString();
            }
            long cur = viewModel.ExpCur;
            long max = viewModel.ExpMax;
            if (expBar != null)
            {
                float frac = max > 0 ? Mathf.Clamp01((float)cur / max) : 0f;
                expBar.style.width = Length.Percent(frac * 100f);
            }
            if (expLabel != null)
            {
                expLabel.text = $"{cur} / {max}";
            }
        }

        private void RebuildShipList()
        {
            if (shipListInner == null)
            {
                return;
            }
            shipListInner.Clear();
            ShipNo selected = viewModel.Selected;
            foreach (ShipyardPopupViewModel.ShipListEntryVm ship in viewModel.BuildShipList())
            {
                shipListInner.Add(BuildShipRow(ship, ship.ShipNo.Value == selected.Value));
            }
        }

        private VisualElement BuildShipRow(
            ShipyardPopupViewModel.ShipListEntryVm ship, bool isSelected)
        {
            var row = new VisualElement();
            row.AddToClassList("shipyard-popup__ship-row");
            if (isSelected)
            {
                row.AddToClassList("shipyard-popup__ship-row--selected");
            }

            var name = new StrokeFillLabel { text = ship.Name, pickingMode = PickingMode.Ignore };
            name.AddToClassList("shipyard-popup__ship-name");
            row.Add(name);

            // Right side is a SINGLE line so every row stays the same height: a building ship shows
            // ONLY "건조 중" (replacing the level chip); any other ship shows ONLY its "조선소 Lv N" chip.
            // (Stacking the chip AND the badge grew only the building row's height — the bug this fixes.)
            var right = new VisualElement { pickingMode = PickingMode.Ignore };
            right.AddToClassList("shipyard-popup__ship-right");
            if (ship.Building)
            {
                var badge = new Label("건조 중") { pickingMode = PickingMode.Ignore };
                badge.AddToClassList("shipyard-popup__ship-building-badge");
                right.Add(badge);
            }
            else
            {
                var lvChip = new Label($"조선소 Lv {ship.ReqLevel}") { pickingMode = PickingMode.Ignore };
                lvChip.AddToClassList("shipyard-popup__ship-lv-chip");
                if (ship.Locked)
                {
                    lvChip.AddToClassList("shipyard-popup__ship-lv-chip--locked");
                }
                right.Add(lvChip);
            }
            row.Add(right);

            // Lock overlay (non-interactive scrim + padlock) when the ship is level-locked. The row
            // itself stays selectable so the player can still inspect a locked ship's detail.
            if (ship.Locked)
            {
                var lockOverlay = new VisualElement { pickingMode = PickingMode.Ignore };
                lockOverlay.AddToClassList("shipyard-popup__ship-lock");
                var lockIcon = new VisualElement { pickingMode = PickingMode.Ignore };
                lockIcon.AddToClassList("shipyard-popup__ship-lock-icon");
                lockOverlay.Add(lockIcon);
                row.Add(lockOverlay);
            }

            ShipNo captured = ship.ShipNo;
            row.RegisterCallback<ClickEvent>(_ => viewModel.Select(captured));
            return row;
        }

        private void RebuildDetail()
        {
            if (!viewModel.HasSelection)
            {
                return;
            }
            if (detailName != null)
            {
                detailName.text = viewModel.SelectedName;
            }

            RebuildStats();

            RebuildMaterials();

            RebuildRewards();
        }

        // Build the 4 FAKE stat tiles (label + value + mini bar). Bar width = Percent(stat percent).
        private void RebuildStats()
        {
            if (statsRow == null)
            {
                return;
            }
            statsRow.Clear();
            foreach (ShipyardPopupViewModel.StatVm stat in viewModel.SelectedStats)
            {
                var tile = new VisualElement { pickingMode = PickingMode.Ignore };
                tile.AddToClassList("shipyard-popup__stat");

                var head = new VisualElement { pickingMode = PickingMode.Ignore };
                head.AddToClassList("shipyard-popup__stat-head");
                var label = new Label(stat.Label) { pickingMode = PickingMode.Ignore };
                label.AddToClassList("shipyard-popup__stat-label");
                var value = new Label(stat.DisplayValue) { pickingMode = PickingMode.Ignore };
                value.AddToClassList("shipyard-popup__stat-value");
                head.Add(label);
                head.Add(value);
                tile.Add(head);

                var barWrap = new VisualElement { pickingMode = PickingMode.Ignore };
                barWrap.AddToClassList("shipyard-popup__stat-bar-wrap");
                var bar = new VisualElement { pickingMode = PickingMode.Ignore };
                bar.AddToClassList("shipyard-popup__stat-bar");
                bar.style.width = Length.Percent(stat.Percent);
                barWrap.Add(bar);
                tile.Add(barWrap);

                statsRow.Add(tile);
            }
        }

        // Build the required-material cells (shared ItemIconView + name). Icons load async under a
        // per-rebuild CancellationTokenSource so a fast reselect never binds a stale texture.
        private void RebuildMaterials()
        {
            if (materialsRow == null)
            {
                return;
            }
            CancelMaterialIconLoads();
            materialIconCts = new CancellationTokenSource();
            CancellationToken ct = materialIconCts.Token;

            materialsRow.Clear();
            foreach (ShipyardPopupViewModel.ShipMaterialVm mat in viewModel.BuildSelectedMaterials())
            {
                var cell = new VisualElement { pickingMode = PickingMode.Ignore };
                cell.AddToClassList("shipyard-popup__material");

                var icon = new ItemIconView();
                icon.AddToClassList("shipyard-popup__material-icon");
                // The icon draws image + grade bar + required count; recolor the count red when the
                // player cannot afford it (item-store affordability, the buildShip-validated pool).
                icon.Bind(null, mat.Grade, mat.Amount, 0, showQuantity: true);
                icon.SetCountInsufficient(mat.IsShort);
                cell.Add(icon);

                var name = new Label(mat.Name) { pickingMode = PickingMode.Ignore };
                name.AddToClassList("shipyard-popup__material-name");
                cell.Add(name);

                materialsRow.Add(cell);
                LoadMaterialIconAsync(icon, mat, ct).Forget();
            }
        }

        private async UniTaskVoid LoadMaterialIconAsync(
            ItemIconView icon, ShipyardPopupViewModel.ShipMaterialVm mat, CancellationToken ct)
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
            catch (OperationCanceledException)
            {
                return;
            }
            if (ct.IsCancellationRequested || tex == null)
            {
                return;
            }
            icon.Bind(tex, mat.Grade, mat.Amount, 0, showQuantity: true);
            icon.SetCountInsufficient(mat.IsShort);
        }

        // Build the 획득 reward cells (exp + built ship), mirroring the material cells. A reward
        // with a real icon address (exp) gets a shared ItemIconView loaded async under a
        // per-rebuild CancellationTokenSource; a null address (built ship — no CMS art; or a
        // missing Exp item) gets a FAKE framed placeholder box instead (no texture load).
        private void RebuildRewards()
        {
            if (rewardsRow == null)
            {
                return;
            }
            CancelRewardIconLoads();
            rewardIconCts = new CancellationTokenSource();
            CancellationToken ct = rewardIconCts.Token;

            rewardsRow.Clear();
            foreach (ShipyardPopupViewModel.ShipRewardVm reward in viewModel.BuildSelectedRewards())
            {
                var cell = new VisualElement { pickingMode = PickingMode.Ignore };
                cell.AddToClassList("shipyard-popup__reward");

                if (string.IsNullOrEmpty(reward.IconAddress))
                {
                    cell.Add(BuildRewardPlaceholder(reward));
                }
                else
                {
                    var icon = new ItemIconView();
                    icon.AddToClassList("shipyard-popup__reward-icon");
                    // Empty box until the async load lands; the count shows immediately.
                    icon.Bind(null, reward.Grade, reward.Amount, 0, showQuantity: reward.ShowCount);
                    cell.Add(icon);
                    LoadRewardIconAsync(icon, reward, ct).Forget();
                }

                var name = new Label(reward.Label) { pickingMode = PickingMode.Ignore };
                name.AddToClassList("shipyard-popup__reward-name");
                cell.Add(name);

                rewardsRow.Add(cell);
            }
        }

        // A framed empty box standing in for a reward with no texture (the built ship, or the
        // degenerate no-Exp-item case). When the reward still carries a count (exp with no icon),
        // the amount is drawn inside the box so it is not silently dropped.
        private static VisualElement BuildRewardPlaceholder(
            ShipyardPopupViewModel.ShipRewardVm reward)
        {
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            box.AddToClassList("shipyard-popup__reward-placeholder");
            if (reward.ShowCount)
            {
                var count = new Label(NumberFormatter.FormatThousands(reward.Amount))
                {
                    pickingMode = PickingMode.Ignore,
                };
                count.AddToClassList("shipyard-popup__reward-placeholder-count");
                box.Add(count);
            }
            return box;
        }

        private async UniTaskVoid LoadRewardIconAsync(
            ItemIconView icon, ShipyardPopupViewModel.ShipRewardVm reward, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(reward.IconAddress))
            {
                return;
            }
            Texture2D tex;
            try
            {
                tex = await iconService.LoadIconAsync(reward.IconAddress, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (ct.IsCancellationRequested || tex == null)
            {
                return;
            }
            icon.Bind(tex, reward.Grade, reward.Amount, 0, showQuantity: reward.ShowCount);
        }

        // ── Footer state machine ─────────────────────────────────────────────────────────

        // Show exactly one of the three footer blocks and fill it. Called on rebuild AND on every
        // ~100ms tick (cheap: display toggles + text/width sets). Building→done flips here when the
        // live fraction reaches 1. The footer mirrors the SELECTED ship (reference design): the
        // selected building ship shows building/done; any other selection shows idle (with a busy
        // note when the shipyard is occupied by another ship).
        private void RefreshFooter()
        {
            if (footerIdle == null || footerBuilding == null || footerDone == null)
            {
                return;
            }

            bool selectedBuilding = viewModel.IsSelectedBuilding;
            float fraction = selectedBuilding ? viewModel.BuildFraction() : 0f;
            bool done = selectedBuilding && fraction >= 1f;
            bool building = selectedBuilding && !done;

            footerIdle.style.display = (!building && !done) ? DisplayStyle.Flex : DisplayStyle.None;
            footerBuilding.style.display = building ? DisplayStyle.Flex : DisplayStyle.None;
            footerDone.style.display = done ? DisplayStyle.Flex : DisplayStyle.None;

            if (building)
            {
                if (buildingName != null)
                {
                    buildingName.text = $"{viewModel.BuildingShipName} 건조 중";
                }
                if (buildBar != null)
                {
                    buildBar.style.width = Length.Percent(fraction * 100f);
                }
                if (buildRemain != null)
                {
                    buildRemain.text = $"남은 시간 {DurationHms.FormatColon(viewModel.BuildRemainingSec())}";
                }
                return;
            }

            if (done)
            {
                // Static done text is set in ApplyStaticText; nothing per-tick to update here.
                return;
            }

            // Idle: enable/disable the CTA + show the disabled reason note.
            string note = viewModel.IdleNote;
            bool canBuild = viewModel.CanBuildSelected;
            if (buildButton != null)
            {
                buildButton.SetEnabled(canBuild);
            }
            if (idleNote != null)
            {
                bool showNote = !canBuild && !string.IsNullOrEmpty(note);
                idleNote.style.display = showNote ? DisplayStyle.Flex : DisplayStyle.None;
                idleNote.text = showNote ? note : string.Empty;
            }
        }

        // ── Progress ticker ──────────────────────────────────────────────────────────────

        private void StartProgressTick()
        {
            if (progressTick == null)
            {
                progressTick = root.schedule.Execute(RefreshFooter).Every(100);
            }
            else
            {
                progressTick.Resume();
            }
        }

        private void StopProgressTick()
        {
            progressTick?.Pause();
        }

        // ── Event handlers ───────────────────────────────────────────────────────────────

        // The shipyard OR the inventory changed (a build/collect, or any spend/gain). Rebuild the
        // header, catalog badges/locks, detail materials affordability, and footer state.
        private void OnShipyardChanged()
        {
            RebuildAll();
        }

        // The selected ship changed — rebuild the detail pane, re-mark the catalog selection, and
        // re-evaluate the footer for the new selection.
        private void OnSelectionChanged()
        {
            RebuildShipList();
            RebuildDetail();
            RefreshFooter();
        }

        private async void OnBuildClicked()
        {
            if (viewModel == null)
            {
                return;
            }
            try
            {
                await viewModel.BuildSelectedAsync();
            }
            catch (Exception e)
            {
                Debug.LogError($"[ShipyardPopupView] BuildSelected failed: {e}");
            }
        }

        private async void OnCollectClicked()
        {
            if (viewModel == null)
            {
                return;
            }
            try
            {
                await viewModel.CollectAsync();
            }
            catch (Exception e)
            {
                Debug.LogError($"[ShipyardPopupView] Collect failed: {e}");
            }
        }

        private void CancelMaterialIconLoads()
        {
            materialIconCts?.Cancel();
            materialIconCts?.Dispose();
            materialIconCts = null;
        }

        private void CancelRewardIconLoads()
        {
            rewardIconCts?.Cancel();
            rewardIconCts?.Dispose();
            rewardIconCts = null;
        }
    }
}
