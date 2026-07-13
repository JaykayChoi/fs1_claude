using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Popup;
using FS1.Core.Toast;
using FS1.Core.UI;
using FS1.Models.Application;
using FS1.ViewModels.Homestead;
using VContainer;

namespace FS1.Views.Homestead
{
    /// <summary>
    /// 공관(Gover) tile-expansion popup. Left = a static territory image
    /// (tile_expand_img sprite, in gover-popup.uss) with a lock scrim shown while the next
    /// expansion step is level-locked; right = the expansion count, description, the
    /// "확장 가능 타일 보유 {owned} / +{N}" stat, the "필요 재화 {icon} {amount}" cost, and the
    /// 취소 / 영토 확장 footer.
    ///
    /// Elements are static — only text / display state / the cost icon change per render — so a
    /// synchronous re-render inside the expand click (localbackend completes synchronously) never
    /// destroys the just-clicked button, unlike the production popup's row rebuilds. The cost icon
    /// uses the shared <see cref="ItemIconView"/> (texture resolved async by
    /// <see cref="IItemIconService"/>); the territory + lock art are static Resources sprites bound
    /// by USS url().
    /// </summary>
    public sealed class GoverPopupView : PopupViewBase
    {
        // 퀘스트 추적용 식별자 — 이 팝업이 열리고 닫힐 때 PopupViewBase 가 PopupVisibilityState 에
        // 기록한다. MainQuestGuide 의 ExpandTile 가이드가 IsOpen(EUiView.Gover) 로
        // 총독부 시설물 → 영토 확장 버튼 단계를 전이한다.
        protected override EUiView? ViewKey => EUiView.Gover;

        private GoverPopupViewModelFactory vmFactory;
        private IItemIconService iconService;

        private GoverPopupViewModel viewModel;
        // Whether OnDisplayChanged is currently attached to viewModel.Display. Tracked so the
        // locale-recreate VM swap keeps attach/detach exactly balanced.
        private bool displayAttached;

        private Label titleLabel;
        private Button closeButton;
        private VisualElement lockOverlay;
        private StrokeFillLabel lockLevelValue;
        private Label countCurrentLabel;
        private Label countNextLabel;
        private Label ownedValueLabel;
        private Label addedValueLabel;
        private VisualElement tilesRow;
        private VisualElement costRow;
        private VisualElement costIconHost;
        private Label costAmountLabel;
        private Label shortMsgLabel;
        private Button cancelButton;
        private Button expandButton;

        // The cost item's shared icon widget, created once and re-bound per render.
        private ItemIconView costIcon;

        // Cancels in-flight cost-icon loads for the current open. Replaced on each open so a close
        // (or re-open) can never bind a stale texture to the reused icon element.
        private CancellationTokenSource iconCts;

        [Inject]
        public void Construct(
            GoverPopupViewModelFactory vmFactory,
            IItemIconService iconService)
        {
            this.vmFactory = vmFactory;
            this.iconService = iconService;
        }

        // facilityId is accepted for call-site symmetry with the other popup factories (the gate
        // lives in GoverPopupFactory); the VM needs no id — the backend owns the count.
        public void OpenPopup(FacilityId facilityId)
        {
            DetachViewModel();
            viewModel?.Dispose();
            viewModel = vmFactory.Create();
            base.OpenPopup();
        }

        protected override void OnFirstOpen()
        {
            QueryElements();
            if (closeButton != null) closeButton.clicked += RequestClose;
            if (cancelButton != null) cancelButton.clicked += RequestClose;
            if (expandButton != null) expandButton.clicked += OnExpandClicked;
        }

        protected override void OnPopupOpened()
        {
            iconCts = new CancellationTokenSource();
            AttachViewModel();
            Render(viewModel.Display.Value);
        }

        protected override void OnPopupClosed()
        {
            DetachViewModel();
            iconCts?.Cancel();
            iconCts?.Dispose();
            iconCts = null;
            viewModel?.Dispose();
            viewModel = null;
        }

        protected override void OnLocaleChanged()
        {
            // The cost item name is locale-aware; re-run the VM's Recompute so the snapshot (and the
            // re-rendered cost icon) refreshes while the popup stays open. Refresh raises
            // Display.ValueChanged → OnDisplayChanged → Render.
            viewModel?.Refresh();
        }

        private void QueryElements()
        {
            titleLabel = root.Q<Label>("gover-popup__title");
            closeButton = root.Q<Button>("gover-popup__close-button");
            lockOverlay = root.Q<VisualElement>("gover-popup__lock-overlay");
            lockLevelValue = root.Q<StrokeFillLabel>("gover-popup__lock-level-value");
            countCurrentLabel = root.Q<Label>("gover-popup__count-current");
            countNextLabel = root.Q<Label>("gover-popup__count-next");
            ownedValueLabel = root.Q<Label>("gover-popup__owned-value");
            addedValueLabel = root.Q<Label>("gover-popup__added-value");
            tilesRow = root.Q<VisualElement>("gover-popup__tiles-row");
            costRow = root.Q<VisualElement>("gover-popup__cost-row");
            costIconHost = root.Q<VisualElement>("gover-popup__cost-icon");
            costAmountLabel = root.Q<Label>("gover-popup__cost-amount");
            shortMsgLabel = root.Q<Label>("gover-popup__short-msg");
            cancelButton = root.Q<Button>("gover-popup__cancel-button");
            expandButton = root.Q<Button>("gover-popup__expand-button");

            // The cost icon fills its fixed host (100%); created once and re-bound per render.
            if (costIconHost != null)
            {
                costIcon = new ItemIconView();
                costIcon.AddToClassList("item-icon--tile");
                costIconHost.Add(costIcon);
            }
        }

        private void Render(GoverPopupViewModel.GoverDisplay d)
        {
            // Count row: {curr} ▸ {next}. At max there is no next step, so show the current count
            // on both sides (the arrow stays but points to the same value — the row still reads).
            if (countCurrentLabel != null) countCurrentLabel.text = d.CurrentCount.ToString();
            if (countNextLabel != null)
            {
                countNextLabel.text = d.MaxReached ? d.CurrentCount.ToString() : d.NextCount.ToString();
            }

            // Lock scrim + level readout: shown only while level-locked. The caption "레벨 제한" is
            // static in UXML; only the required-level number is bound here (rendered red via USS).
            if (lockOverlay != null) lockOverlay.EnableInClassList("hidden", !d.Locked);
            if (lockLevelValue != null) lockLevelValue.text = d.RequiredLevel.ToString();

            // Tile + cost stats are meaningless at max (no next step) — hide them there.
            if (tilesRow != null) tilesRow.EnableInClassList("hidden", d.MaxReached);
            if (costRow != null) costRow.EnableInClassList("hidden", d.MaxReached);

            if (ownedValueLabel != null) ownedValueLabel.text = $"보유 {d.OwnedTiles} 타일";
            if (addedValueLabel != null) addedValueLabel.text = $"+{d.AddedTiles}";

            if (costAmountLabel != null)
            {
                costAmountLabel.text = d.ItemAmount.ToString();
                // Recolor the amount red when unaffordable — a display-only affordability cue.
                costAmountLabel.style.color = new StyleColor(
                    d.CurrencyShort ? new Color(1f, 0.51f, 0.47f) : new Color(0.953f, 0.769f, 0.29f));
            }

            RenderCostIcon(d);

            // Inline "재화 부족" alert only when the player cannot afford the (existing) cost.
            if (shortMsgLabel != null)
            {
                shortMsgLabel.EnableInClassList("hidden", d.MaxReached || !d.CurrencyShort);
            }

            RenderExpandButton(d);
        }

        private void RenderCostIcon(GoverPopupViewModel.GoverDisplay d)
        {
            if (costIcon == null)
            {
                return;
            }
            if (d.MaxReached)
            {
                return;
            }
            // Rarity border shows immediately; the texture is swapped in async.
            costIcon.Bind(null, d.ItemGrade, 0, 0, showQuantity: false);
            LoadCostIconAsync(d.ItemIconAddress, d.ItemGrade).Forget();
        }

        // Expand button 3-state:
        //   maxReached → disabled "최대 확장 완료"
        //   locked     → disabled "레벨 {req} 필요" (the lock scrim also shows the level)
        //   otherwise  → enabled "영토 확장" (a currency-short press is caught by the client guard)
        private void RenderExpandButton(GoverPopupViewModel.GoverDisplay d)
        {
            if (expandButton == null)
            {
                return;
            }
            if (d.MaxReached)
            {
                expandButton.text = "최대 확장 완료";
                expandButton.SetEnabled(false);
                return;
            }
            if (d.Locked)
            {
                expandButton.text = $"레벨 {d.RequiredLevel} 필요";
                expandButton.SetEnabled(false);
                return;
            }
            expandButton.text = "영토 확장";
            expandButton.SetEnabled(true);
        }

        private async void OnExpandClicked()
        {
            if (viewModel == null)
            {
                return;
            }
            GoverPopupViewModel.GoverDisplay d = viewModel.Display.Value;
            // Locked / max are gated by the disabled button; defend anyway.
            if (d.MaxReached || d.Locked)
            {
                return;
            }

            // Client-side pre-flight: block a doomed expand (not enough of the cost item) with the
            // ConstraintMessage toast instead of round-tripping it into a server-error toast.
            string blockKey = viewModel.GetExpandBlockKey();
            if (blockKey != null)
            {
                ToastMsg.Show(CmsLocalization.Get("ConstraintMessage", blockKey, blockKey));
                return;
            }

            expandButton.SetEnabled(false);
            bool ok;
            try
            {
                ok = await viewModel.ExpandAsync();
            }
            catch (Exception e)
            {
                Debug.LogError($"[GoverPopupView] ExpandTile failed: {e}");
                RenderExpandButton(viewModel?.Display.Value ?? default);
                return;
            }
            // The popup may have been closed mid-await (backdrop/ESC) — its VM is then disposed/null.
            if (viewModel == null)
            {
                return;
            }
            if (ok)
            {
                // Success — the count auto-propagates via the L2C.ExpandTile event; just close.
                RequestClose();
                return;
            }
            // Reject (already toasted by ServerErrorService) — restore the button state.
            RenderExpandButton(viewModel.Display.Value);
        }

        private async UniTaskVoid LoadCostIconAsync(string address, EItemGrade grade)
        {
            if (string.IsNullOrEmpty(address) || iconCts == null)
            {
                return;
            }
            CancellationToken ct = iconCts.Token;
            Texture2D tex;
            try
            {
                tex = await iconService.LoadIconAsync(address, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (ct.IsCancellationRequested || tex == null || costIcon == null)
            {
                return;
            }
            costIcon.Bind(tex, grade, 0, 0, showQuantity: false);
        }

        private void AttachViewModel()
        {
            if (viewModel != null && !displayAttached)
            {
                viewModel.Display.ValueChanged += OnDisplayChanged;
                displayAttached = true;
            }
        }

        private void DetachViewModel()
        {
            if (viewModel != null && displayAttached)
            {
                viewModel.Display.ValueChanged -= OnDisplayChanged;
                displayAttached = false;
            }
        }

        private void OnDisplayChanged(GoverPopupViewModel.GoverDisplay d)
        {
            Render(d);
        }
    }
}
