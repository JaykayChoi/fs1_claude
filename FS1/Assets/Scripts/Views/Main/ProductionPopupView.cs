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
using FS1.Core.Utility;
using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Game.World.Coords;
using FS1.Models.Application;
using FS1.ViewModels.Main;
using VContainer;

namespace FS1.Views.Main
{
    /// <summary>
    /// Production-facility popup. Faithful re-creation of Facility_Popup.html: a recipe
    /// list (생산 목록) where each row shows the recipe's material item icons left of a »
    /// arrow and its product item icons to the right, a current-production card, and a
    /// crew tab (동료 배치) that assigns/unassigns facility-type crews.
    ///
    /// All item / crew icons use the shared <see cref="ItemIconView"/> (textures resolved
    /// async by <see cref="IItemIconService"/>) — the same widget the storage popup and
    /// quest rewards use. The recipe rows and crew rows are built imperatively here; their
    /// styling lives in production-popup-view.uss.
    ///
    /// This pass is visual + CMS-data only: the timer / 획득하기 / 생산 buttons have no
    /// production mechanic behind them yet, so the timer is static. Crew assignment IS
    /// wired (<see cref="ProductionPopupViewModel.AssignAsync"/>).
    /// </summary>
    public sealed class ProductionPopupView : PopupViewBase
    {
        // 퀘스트 추적용 식별자 — 이 팝업이 열리고 닫힐 때 PopupViewBase 가 PopupVisibilityState 에
        // 기록한다(자동완료 게이팅 등에서 IsOpen(EUiView.ProductionPopup) 로 조회).
        protected override EUiView? ViewKey => EUiView.ProductionPopup;

        private const string LocTable = "CommonUI";
        private const string LocNoMaterial = "Loc_Production_NoMaterial";
        // Produce-button label for the active recipe while no crew is assigned (생산 대기).
        private const string LocProductionWaiting = "Loc_Production_Waiting";
        // Shared "재료 부족" toast (reused) shown when 생산 is pressed without enough materials.
        private const string LocNotEnoughItem = "Loc_NotEnoughItem";
        // Confirm-popup message when stopping an actively-producing facility (생산 중 button).
        private const string LocStopConfirm = "Loc_Production_StopConfirm";

        // Produce-button label auto-fit (see FitProduceButtonText). The button is fixed-width in
        // production-popup-view.uss, so a label wider than its inner box is shrunk to fit rather
        // than widening the button. Base size mirrors that USS font-size; the floor keeps even a
        // long localized label legible; the attempt cap bounds the wait-for-layout reschedule.
        private const float ProduceButtonBaseFontSize = 25f;
        private const float ProduceButtonMinFontSize = 15f;
        private const int ProduceFitMaxAttempts = 8;

        private ProductionPopupViewModelFactory vmFactory;
        private IItemIconService iconService;
        private FS1.Factories.RewardPopupFactory rewardPopupFactory;
        // Shared two-button confirm popup, used for the "생산을 중단하시겠습니까?" stop prompt.
        private FS1.Factories.ConfirmPopupFactory confirmPopupFactory;

        private ProductionPopupViewModel viewModel;
        private FacilityId currentFacilityId;
        // Whether OnVmChanged is currently attached to viewModel.Changed. Tracked so the
        // attach/detach across the locale-recreate VM swap stays exactly balanced (a leaked
        // handler would keep a dead VM re-rendering a detached View).
        private bool vmChangedAttached;
        // The production_no the recipe list was last built for. Used to rebuild the rows only
        // when the running recipe actually changes, so an unrelated inventory delta does not
        // reset the user's scroll position.
        private int lastRenderedProductionNo;
        // The crew-assigned state the recipe list was last built for. Rebuild the rows when this
        // flips too, so the active recipe's button switches 생산 대기 ↔ 생산 중 the instant a crew is
        // assigned/removed (production_no alone does not change on a crew assign).
        private bool lastRenderedHasCrew;
        // Coalesced next-frame refresh guards (see RequestRefresh). refreshScheduled prevents
        // stacking multiple scheduled runs within a frame; refreshCompanionsPending records
        // whether the pending run must also rebuild the companion list (only assign needs it).
        private bool refreshScheduled;
        private bool refreshCompanionsPending;

        private Label titleLabel;
        private Button closeButton;
        private VisualElement prodOutputs;
        private VisualElement companionAvatar;
        // The slot wraps both the avatar and the info text; click anywhere on it when empty
        // to jump to the companions tab. Registered on the slot (not the label) so the entire
        // left-icon + right-text row is the hit target, not just the text.
        private VisualElement companionSlot;
        private Label companionName;
        private Label companionEmptyHint;
        private Button tabRecipes;
        private Button tabCompanions;
        private ScrollView panelRecipes;
        // The recipe row currently producing (recipe.No == CurrentProductionNo), captured on
        // rebuild so OnPopupOpened can scroll it into view. Null when nothing is producing.
        private VisualElement producingRecipeRow;
        private ScrollView panelCompanions;
        private Button collectButton;
        private VisualElement timerBar;
        private Label timerLabel;
        // ~100ms progress ticker for the smooth production bar + count label. Created once on
        // the cached popup's stable root, then Resume/Pause across open/close (never re-created,
        // so paused items do not stack).
        private IVisualElementScheduledItem progressTick;

        // Cancels in-flight icon loads for the current open. Replaced on each open, so a
        // close (or re-open) can never bind a stale texture to a reused element.
        private CancellationTokenSource iconCts;
        // True while a 획득 (getProducedItems) request is in flight. The collect button is only
        // disabled once the grant response lands (via OnVmChanged), so without this guard repeated
        // taps during the round-trip each fire another getProducedItems — the first collects, the
        // rest reject with FacilityNothingToCollect. Set synchronously before the first await.
        // TODO(jaykay, 2026-06-26): 공용 input blocker 추가 필요함.
        private bool collecting;

        [Inject]
        public void Construct(
            ProductionPopupViewModelFactory vmFactory,
            IItemIconService iconService,
            FS1.Factories.RewardPopupFactory rewardPopupFactory,
            FS1.Factories.ConfirmPopupFactory confirmPopupFactory)
        {
            this.vmFactory = vmFactory;
            this.iconService = iconService;
            this.rewardPopupFactory = rewardPopupFactory;
            this.confirmPopupFactory = confirmPopupFactory;
        }

        public void OpenPopup(FacilityId facilityId)
        {
            currentFacilityId = facilityId;
            // Detach from the previous VM before disposing/replacing it (balanced sub/unsub).
            DetachViewModel();
            viewModel?.Dispose();
            viewModel = vmFactory.Create(facilityId);
            base.OpenPopup();
        }

        protected override void OnLocaleChanged()
        {
            // CMS text (facility name, item names) changed — rebuild the VM and the
            // text-bearing UI while the popup stays open. The VM owns the FacilityUpdated/
            // ItemsChanged subscriptions, so detach OnVmChanged from the OLD VM before
            // disposing it and re-attach to the NEW one — else a locale switch mid-open leaks
            // a handler on the orphaned VM.
            DetachViewModel();
            viewModel?.Dispose();
            viewModel = vmFactory.Create(currentFacilityId);
            AttachViewModel();
            RefreshHeader();
            lastRenderedProductionNo = viewModel?.CurrentProductionNo ?? 0;
            lastRenderedHasCrew = viewModel?.HasAssignedCrew ?? false;
            RebuildProductionList();
            BuildCompanionList();
            RefreshCompletedCard();
            RefreshAssignedSlot();
            UpdateCollectButton();
            // Rebuilt lists can be shorter than before the locale switch; without this the
            // cached panels keep their old scroll offset and render clipped/blank.
            ResetScrollOffsets();
        }

        protected override void OnPopupOpened()
        {
            // Elements + static button handlers are wired once in OnFirstOpen. Per open we (re)bind
            // the swapped VM's Changed handler and rebuild content.
            AttachViewModel();
            iconCts = new CancellationTokenSource();
            // Clear any pending refresh state from a previous open (a scheduled refresh that had
            // not yet fired must not block this open's RequestRefresh).
            refreshScheduled = false;
            refreshCompanionsPending = false;

            RefreshHeader();
            lastRenderedProductionNo = viewModel?.CurrentProductionNo ?? 0;
            lastRenderedHasCrew = viewModel?.HasAssignedCrew ?? false;
            RebuildProductionList();
            BuildCompanionList();
            RefreshCompletedCard();
            RefreshAssignedSlot();
            UpdateCollectButton();
            SwitchTab("recipes");
            ResetScrollOffsets();
            // After resetting to the top, reveal the producing row if it is below the fold.
            ScrollToProducingRow();
            StartProgressTick();
        }

        // The popup is cached and reused, so a panel's scrollOffset would otherwise carry
        // over from the previous open / pre-rebuild content (UI_TOOLKIT §3).
        private void ResetScrollOffsets()
        {
            if (panelRecipes != null) panelRecipes.scrollOffset = Vector2.zero;
            if (panelCompanions != null) panelCompanions.scrollOffset = Vector2.zero;
        }

        protected override void OnPopupClosed()
        {
            StopProgressTick();
            // Detach OnVmChanged BEFORE disposing the VM so no handler is left bound to it.
            // (Static element/button handlers are instance-lifetime — wired once in OnFirstOpen,
            // never torn down, since the cached elements are never recreated.)
            DetachViewModel();
            // Dismiss any open item tooltip owned by this popup's icons.
            ItemTooltip.Hide();
            iconCts?.Cancel();
            iconCts?.Dispose();
            iconCts = null;
            viewModel?.Dispose();
            viewModel = null;
        }

        private void QueryElements()
        {
            titleLabel = root.Q<Label>("production-popup__title");
            closeButton = root.Q<Button>("production-popup__close-button");
            prodOutputs = root.Q<VisualElement>("production-popup__prod-outputs");
            companionAvatar = root.Q<VisualElement>("production-popup__companion-avatar");
            companionSlot = root.Q<VisualElement>("production-popup__companion-slot");
            companionName = root.Q<Label>("production-popup__companion-name");
            companionEmptyHint = root.Q<Label>("production-popup__companion-empty-hint");
            tabRecipes = root.Q<Button>("production-popup__tab-recipes");
            tabCompanions = root.Q<Button>("production-popup__tab-companions");
            panelRecipes = root.Q<ScrollView>("production-popup__panel-recipes");
            panelCompanions = root.Q<ScrollView>("production-popup__panel-companions");
            // Production-progress + collect elements already exist in the uxml — wire them.
            collectButton = root.Q<Button>("production-popup__btn-collect");
            timerBar = root.Q<VisualElement>("production-popup__timer-bar");
            timerLabel = root.Q<Label>("production-popup__timer-label");

            // Scrollbars hidden (drag + wheel still scroll); the content container reclaims
            // the scrollbar width so the full-width rows span the whole panel.
            if (panelRecipes != null)
            {
                panelRecipes.verticalScrollerVisibility = ScrollerVisibility.Hidden;
                panelRecipes.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                panelRecipes.contentContainer.style.paddingTop = 14;
                panelRecipes.contentContainer.style.paddingBottom = 14;
                panelRecipes.contentContainer.style.paddingLeft = 22;
                panelRecipes.contentContainer.style.paddingRight = 22;
            }
            if (panelCompanions != null)
            {
                panelCompanions.verticalScrollerVisibility = ScrollerVisibility.Hidden;
                panelCompanions.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                panelCompanions.contentContainer.style.paddingTop = 14;
                panelCompanions.contentContainer.style.paddingBottom = 14;
                panelCompanions.contentContainer.style.paddingLeft = 22;
                panelCompanions.contentContainer.style.paddingRight = 22;
            }

            // Drag-scroll manipulators: enabled once (QueryElements runs once, from OnFirstOpen).
            if (panelRecipes != null) ScrollViewDragScroll.Enable(panelRecipes, ScrollAxis.Vertical);
            if (panelCompanions != null) ScrollViewDragScroll.Enable(panelCompanions, ScrollAxis.Vertical);
        }

        // Element queries + element-bound (instance-lifetime) handler wiring. Runs exactly once
        // per cached instance (PopupViewBase gates this before the first OnPopupOpened), so the
        // button `.clicked` subscriptions cannot stack when an already-open popup is re-opened
        // (the original 획득하기 double-fire). The per-open VM subscription lives in
        // AttachViewModel/DetachViewModel; the dynamic per-recipe (btnProduce) / per-crew
        // (btnAssign) row handlers live in RebuildProductionList, wired on rows rebuilt each
        // open — they must NOT move here.
        protected override void OnFirstOpen()
        {
            QueryElements();
            // once-per-instance (OnFirstOpen) — wired via OnClick (RegisterCallback) so a stray
            // re-wire cannot stack the way `.clicked +=` would.
            if (closeButton != null) closeButton.OnClick(RequestClose);
            if (tabRecipes != null) tabRecipes.OnClick(OnTabRecipesClicked);
            if (tabCompanions != null) tabCompanions.OnClick(OnTabCompanionsClicked);
            if (collectButton != null) collectButton.OnClick(OnCollectClicked);
            // The companion slot (avatar + hint text) doubles as a shortcut into the 동료 배치
            // tab when no crew is assigned. Registered on the slot container so the entire row
            // (icon area on the left + text on the right) is the hit target — not just the label.
            if (companionSlot != null)
            {
                companionSlot.RegisterCallback<ClickEvent>(OnCompanionSlotClicked);
            }
        }

        private void OnTabRecipesClicked() => SwitchTab("recipes");

        private void OnTabCompanionsClicked() => SwitchTab("companions");

        // Companion slot click: jump to the 동료 배치 tab so the player can assign a crew.
        // Fires only when the empty hint is visible (no crew assigned). RefreshAssignedSlot adds
        // the `hidden` class to companionEmptyHint once a crew is placed, so that class doubles as
        // the "is empty" guard here — no separate state needed. Switching while already on the
        // companions tab is a no-op (SwitchTab re-applies identical state).
        private void OnCompanionSlotClicked(ClickEvent evt)
        {
            if (companionEmptyHint == null || companionEmptyHint.ClassListContains("hidden"))
            {
                return;
            }
            SwitchTab("companions");
        }

        private void RefreshHeader()
        {
            if (viewModel == null || titleLabel == null)
            {
                return;
            }
            titleLabel.text = viewModel.FacilityName;
        }

        private void SwitchTab(string tab)
        {
            bool isRecipes = tab == "recipes";
            tabRecipes?.EnableInClassList("production-popup__tab--active", isRecipes);
            tabCompanions?.EnableInClassList("production-popup__tab--active", !isRecipes);
            panelRecipes?.EnableInClassList("hidden", !isRecipes);
            panelCompanions?.EnableInClassList("hidden", isRecipes);
        }

        // ── Production list ──────────────────────────────────────────────────────────

        private void RebuildProductionList()
        {
            if (panelRecipes == null || viewModel == null)
            {
                return;
            }
            panelRecipes.Clear();
            producingRecipeRow = null;
            int currentNo = viewModel.CurrentProductionNo;
            foreach (ProductionPopupViewModel.RecipeView recipe in viewModel.Recipes)
            {
                VisualElement row = CreateRecipeRow(recipe);
                panelRecipes.Add(row);
                if (recipe.No != 0 && recipe.No == currentNo)
                {
                    producingRecipeRow = row;
                }
            }
        }

        // On open, bring the currently-producing recipe row into view when it is scrolled off.
        // Uses UI Toolkit's built-in ScrollView.ScrollTo, which scrolls the MINIMUM amount — so
        // it is a no-op when the row is already visible, and otherwise scrolls just enough to
        // reveal it. Deferred one scheduler tick so the freshly-rebuilt rows have a resolved
        // layout for ScrollTo to measure. No-op when nothing is producing.
        private void ScrollToProducingRow()
        {
            if (panelRecipes == null || producingRecipeRow == null)
            {
                return;
            }
            panelRecipes.schedule.Execute(() =>
            {
                if (panelRecipes != null && producingRecipeRow != null &&
                    producingRecipeRow.panel != null)
                {
                    panelRecipes.ScrollTo(producingRecipeRow);
                }
            });
        }

        // HERO row: [ materials » (arrow + duration) products ] [ produce button ].
        // The content area (everything but the button) flex-grows so the » sits centered
        // between the materials and the products; the button is pinned to the far right.
        private VisualElement CreateRecipeRow(ProductionPopupViewModel.RecipeView recipe)
        {
            var item = new VisualElement();
            item.AddToClassList("production-popup__prod-item");

            // Region excluding the button — the » is centered within it.
            var content = new VisualElement();
            content.AddToClassList("production-popup__prod-content");

            var heroIn = new VisualElement();
            heroIn.AddToClassList("production-popup__hero-in");
            if (recipe.Materials.Count == 0)
            {
                // Recipes with no inputs show a localized "재료 없음" in the materials zone.
                var noMaterial = new Label(L(LocNoMaterial));
                noMaterial.AddToClassList("production-popup__no-material");
                heroIn.Add(noMaterial);
            }
            else
            {
                foreach (ProductionPopupViewModel.ItemSlot material in recipe.Materials)
                {
                    heroIn.Add(CreateIoSlot(material, isMaterial: true));
                }
            }
            content.Add(heroIn);

            var center = new VisualElement();
            center.AddToClassList("production-popup__hero-center");
            var arrow = new Label("»");
            arrow.AddToClassList("production-popup__hero-arrow");
            center.Add(arrow);
            var time = new Label(DurationHms.Format(recipe.DurationSec));
            time.AddToClassList("production-popup__hero-time");
            center.Add(time);
            content.Add(center);

            var heroOut = new VisualElement();
            heroOut.AddToClassList("production-popup__hero-out");
            foreach (ProductionPopupViewModel.ItemSlot product in recipe.Products)
            {
                heroOut.Add(CreateIoSlot(product, isMaterial: false));
            }
            content.Add(heroOut);

            item.Add(content);

            // Produce button (far right), 3-state by the producing 2-AND:
            //   active recipe + crew assigned → "생산 중"
            //   active recipe + NO crew       → "생산 대기" (recipe set, waiting for a worker)
            //   not the active recipe         → "생산"
            // The active recipe's button is styled busy in both producing/waiting states. Pressing
            // it sets this facility's active recipe via ChangeProductionAsync; the handler is wired
            // even on the busy row because pressing 생산 while output is pending (or on the
            // already-running recipe, or without enough materials) is caught by the client-side
            // pre-flight in OnProduceClicked (a toast), so the doomed request is blocked first.
            bool isActiveRecipe = recipe.No != 0 && recipe.No == viewModel.CurrentProductionNo;
            bool isProducing = isActiveRecipe && viewModel.HasAssignedCrew;
            var btnProduce = new Button();
            btnProduce.AddToClassList("production-popup__btn-produce");
            // Unique per-recipe element name so the guided-produce tutorial overlay
            // (TutorialGuideOverlayView, ProduceButton stage) can resolve THIS recipe's button
            // by production No via panel.visualTree.Q("produce-btn-{No}") — the same Q(name)
            // path MQ1's card/button targets use. recipe.No == the CMS ProductionNo; the busy
            // (active-recipe) row keeps its name too, but the guide only ever targets the
            // not-yet-started recipe, so that case is moot. Purely an addressing handle — click
            // behavior below is unchanged.
            btnProduce.name = $"produce-btn-{recipe.No}";
            if (isActiveRecipe)
            {
                btnProduce.AddToClassList("production-popup__btn-produce--busy");
            }
            btnProduce.text = isProducing ? "생산 중"
                : isActiveRecipe ? L(LocProductionWaiting) : "생산";
            int recipeNo = recipe.No;
            btnProduce.clicked += () => OnProduceClicked(recipeNo);
            item.Add(btnProduce);
            // Shrink the label if it would overflow the fixed-width pill (scheduled: needs layout).
            FitProduceButtonText(btnProduce);

            return item;
        }

        // The produce button is fixed-width in USS (so its label length never shifts the row's
        // centered » arrow). A label wider than the button's inner box is shrunk to fit by lowering
        // its font size — UI Toolkit has no USS text-auto-size, so this mirrors the C# fit pattern
        // used by ConfirmPopupView.FitQuestionText, here for a single line measured by width.
        private static void FitProduceButtonText(Button btn)
        {
            // Reset to the base size first so a recycled value never carries over (rows are rebuilt,
            // but a button could in principle be re-fit; keep this self-contained and idempotent).
            btn.style.fontSize = ProduceButtonBaseFontSize;
            ScheduleProduceFit(btn, ProduceFitMaxAttempts);
        }

        // One deferred fit pass. Button derives from TextElement, so MeasureTextSize gives the
        // label's natural single-line width at the (just-reset) base font. Deferred because
        // resolvedStyle.width/padding are only valid after a layout pass.
        private static void ScheduleProduceFit(Button btn, int attemptsLeft)
        {
            btn.schedule.Execute(() =>
            {
                // The row was removed (list rebuilt / popup closed) before layout resolved.
                if (btn.panel == null)
                {
                    return;
                }
                float innerWidth = btn.resolvedStyle.width
                    - btn.resolvedStyle.paddingLeft - btn.resolvedStyle.paddingRight;
                // Width not resolved yet (0 before the first layout, or while the recipes tab is
                // hidden). Retry a bounded number of frames, then give up at the base size — which
                // already fits every Korean label inside the fixed pill, so no overflow results.
                if (innerWidth <= 1f)
                {
                    if (attemptsLeft > 0)
                    {
                        ScheduleProduceFit(btn, attemptsLeft - 1);
                    }
                    return;
                }
                // Natural single-line width (width Undefined = unwrapped) at the base font.
                float textWidth = btn.MeasureTextSize(
                    btn.text, 0f, VisualElement.MeasureMode.Undefined,
                    0f, VisualElement.MeasureMode.Undefined).x;
                // Overflow → scale the font down proportionally (single-line text width tracks
                // font size ~linearly), clamped to a legible floor.
                if (textWidth > innerWidth)
                {
                    float scaled = ProduceButtonBaseFontSize * (innerWidth / textWidth);
                    btn.style.fontSize = Mathf.Max(ProduceButtonMinFontSize, scaled);
                }
            });
        }

        // One item icon slot backed by the shared ItemIconView. The rarity border + quantity show
        // immediately; the texture is swapped in async. For MATERIAL slots (isMaterial), the count
        // is recolored red when the player can't cover the required amount from the combined
        // homestead pool (warehouse + docked 선창) — a display-only affordability cue, never a
        // purchase guard. Product slots never get the check (recoloring an output count is meaningless).
        private VisualElement CreateIoSlot(ProductionPopupViewModel.ItemSlot slot, bool isMaterial)
        {
            var wrap = new VisualElement();
            wrap.AddToClassList("production-popup__io-slot");

            var icon = new ItemIconView();
            icon.AddToClassList("item-icon--tile");
            icon.Bind(null, slot.Grade, slot.Amount, 0, showQuantity: true);
            if (isMaterial && viewModel != null)
            {
                icon.SetCountInsufficient(viewModel.IsMaterialShort(slot.No, slot.Amount));
            }
            // Pressing the icon shows the shared click-anchored tooltip.
            icon.EnableTooltip(slot.Name, slot.TypeText, slot.Description);
            wrap.Add(icon);

            LoadIconAsync(icon, slot.IconAddress, slot.Grade, slot.Amount, true).Forget();
            return wrap;
        }

        // ── 생산 완료 card ────────────────────────────────────────────────────────────

        // Fills the 생산 완료 card with the facility's SETTLED, collectable output (the products
        // of produced_production_no × produced_count) — shown whenever there is output to collect,
        // even if production is no longer active. Each product is a 2× icon (count on its badge,
        // name below). Empty when nothing is collectable.
        private void RefreshCompletedCard()
        {
            if (prodOutputs == null)
            {
                return;
            }
            prodOutputs.Clear();

            IReadOnlyList<ProductionPopupViewModel.ItemSlot> products =
                viewModel?.GetCompletedProducts();
            if (products == null)
            {
                return;
            }
            foreach (ProductionPopupViewModel.ItemSlot product in products)
            {
                prodOutputs.Add(CreateProducedSlot(product));
            }
        }

        // One completed-output slot: a single item icon with the produced count on its quantity
        // badge. Sized so three fit across the card; the item name lives in the icon tooltip (no
        // label). The shared ItemIconView fills 100% of the slot, so the slot's USS class carries
        // the size and the count badge + grade bar auto-scale to it.
        private VisualElement CreateProducedSlot(ProductionPopupViewModel.ItemSlot product)
        {
            var slot = new VisualElement();
            slot.AddToClassList("production-popup__produced-slot");

            var icon = new ItemIconView();
            icon.AddToClassList("item-icon--tile");
            icon.Bind(null, product.Grade, product.Amount, 0, showQuantity: true);
            icon.EnableTooltip(product.Name, product.TypeText, product.Description);
            slot.Add(icon);

            LoadIconAsync(icon, product.IconAddress, product.Grade, product.Amount, true).Forget();
            return slot;
        }

        // One-shot CommonUI lookup for static UI text. Recipe rows are rebuilt on locale
        // change (OnLocaleChanged → RebuildProductionList), so the text refreshes.
        private static string L(string key)
        {
            return LocalizationSettings.StringDatabase.GetLocalizedString(LocTable, key);
        }

        // ── Assigned-companion slot (left panel) ─────────────────────────────────────

        private void RefreshAssignedSlot()
        {
            if (companionAvatar == null)
            {
                return;
            }
            companionAvatar.Clear();

            ProductionPopupViewModel.CrewView assigned = viewModel?.GetAssignedCrew();
            if (assigned == null)
            {
                companionAvatar.AddToClassList("production-popup__companion-avatar--empty");
                if (companionName != null)
                {
                    companionName.text = string.Empty;
                    companionName.AddToClassList("hidden");
                }
                companionEmptyHint?.RemoveFromClassList("hidden");
                return;
            }

            companionAvatar.RemoveFromClassList("production-popup__companion-avatar--empty");
            var icon = new ItemIconView();
            icon.AddToClassList("item-icon--tile");
            icon.Bind(null, assigned.Grade, 0, 0, showQuantity: false);
            companionAvatar.Add(icon);
            LoadIconAsync(icon, assigned.IconAddress, assigned.Grade, 0, false).Forget();

            if (companionName != null)
            {
                companionName.text = assigned.Name;
                companionName.RemoveFromClassList("hidden");
            }
            companionEmptyHint?.AddToClassList("hidden");
        }

        // ── Crew tab ─────────────────────────────────────────────────────────────────

        private void BuildCompanionList()
        {
            if (panelCompanions == null || viewModel == null)
            {
                return;
            }
            panelCompanions.Clear();
            foreach (ProductionPopupViewModel.CrewView crew in viewModel.BuildCrews())
            {
                panelCompanions.Add(CreateCrewRow(crew));
            }
            // The list height can shrink on rebuild (e.g. an "{name}에 배치중" hint label drops when
            // a crew is assigned here); clamp the stale scroll offset on the next layout so a row
            // can't be left clipped below the viewport (UI_TOOLKIT §3). ScrollView does not
            // auto-clamp scrollOffset when its content shrinks.
            ClampCompanionScroll();
        }

        private void ClampCompanionScroll()
        {
            if (panelCompanions == null)
            {
                return;
            }
            // Deferred one layout pass so contentContainer/viewport heights are resolved.
            panelCompanions.schedule.Execute(() =>
            {
                if (panelCompanions == null)
                {
                    return;
                }
                float max = Mathf.Max(0f,
                    panelCompanions.contentContainer.layout.height
                    - panelCompanions.contentViewport.layout.height);
                float clampedY = Mathf.Clamp(panelCompanions.scrollOffset.y, 0f, max);
                if (!Mathf.Approximately(clampedY, panelCompanions.scrollOffset.y))
                {
                    panelCompanions.scrollOffset =
                        new Vector2(panelCompanions.scrollOffset.x, clampedY);
                }
            });
        }

        private VisualElement CreateCrewRow(ProductionPopupViewModel.CrewView crew)
        {
            bool assignedHere = crew.Status == ProductionPopupViewModel.CrewAssignStatus.AssignedHere;

            var item = new VisualElement();
            item.AddToClassList("production-popup__companion-item");
            if (assignedHere)
            {
                item.AddToClassList("production-popup__companion-item--assigned");
            }

            var avatarWrap = new VisualElement();
            avatarWrap.AddToClassList("production-popup__companion-item-avatar");
            var avatar = new ItemIconView();
            avatar.AddToClassList("item-icon--tile");
            avatar.Bind(null, crew.Grade, 0, 0, showQuantity: false);
            avatarWrap.Add(avatar);
            LoadIconAsync(avatar, crew.IconAddress, crew.Grade, 0, false).Forget();
            item.Add(avatarWrap);

            var info = new VisualElement();
            info.AddToClassList("production-popup__companion-item-info");
            var nameLabel = new Label(crew.Name);
            nameLabel.AddToClassList("production-popup__companion-item-name");
            info.Add(nameLabel);
            // Only crews placed at a DIFFERENT facility show the "{name}에 배치중" hint.
            if (crew.Status == ProductionPopupViewModel.CrewAssignStatus.AssignedElsewhere)
            {
                var status = new Label($"{crew.OtherFacilityName}에 배치중");
                status.AddToClassList("production-popup__companion-item-status");
                info.Add(status);
            }
            item.Add(info);

            var actions = new VisualElement();
            actions.AddToClassList("production-popup__companion-item-actions");
            var btnAssign = new Button();
            btnAssign.AddToClassList("production-popup__btn-assign");
            if (assignedHere)
            {
                btnAssign.AddToClassList("production-popup__btn-assign--assigned");
            }
            btnAssign.text = assignedHere ? "배치 해제" : "배치";
            // Assigning a crew already here clears the facility's crew (CrewNo 0); any other
            // crew is assigned/moved here by its own No.
            CrewNo target = assignedHere ? new CrewNo(0) : crew.No;
            btnAssign.clicked += () => OnAssignClicked(target);
            actions.Add(btnAssign);
            item.Add(actions);

            return item;
        }

        private async void OnAssignClicked(CrewNo crewNo)
        {
            if (viewModel == null)
            {
                return;
            }
            try
            {
                await viewModel.AssignAsync(crewNo);
            }
            catch (Exception e)
            {
                Debug.LogError($"[ProductionPopupView] AssignCrew failed: {e}");
            }
            // No manual refresh here: the crew cache updates and raises CrewStore.Loaded →
            // viewModel.Changed(true) → OnVmChanged(true) → a deferred companion rebuild against
            // FRESH crew data. Driving the rebuild off the data source (not this click handler)
            // is what fixes the "just-assigned row disappears" race.
        }

        // ── Production: start / collect / progress ───────────────────────────────────

        // Produce-button press. The pressed recipe row is in one of three states (CreateRecipeRow):
        //   - 생산 중 (this IS the active recipe AND a crew is assigned): pressing STOPS production.
        //     Confirm first ("생산을 중단하시겠습니까?"); on 확인, send changeProduction(0).
        //   - 생산 대기 (this IS the active recipe but NO crew): pressing STOPS too, but with no
        //     confirm — nothing is actually producing to lose — so send changeProduction(0) at once.
        //   - 생산 (a DIFFERENT recipe): START it, after a client-side pre-flight that blocks the
        //     locally-decidable doomed cases (uncollected output on a switch; not enough materials)
        //     with a toast so no doomed request is sent.
        // Success flows back through FacilityChangeProduction → FacilityStore → FacilityUpdated →
        // viewModel.Changed → OnVmChanged, which re-renders the row. Residual backend rejections
        // still surface via the backend's standard error/toast path (we do not swallow them).
        private void OnProduceClicked(int productionNo)
        {
            if (viewModel == null)
            {
                return;
            }

            // Pressing the ACTIVE recipe's button = STOP it (changeProduction → 0).
            if (productionNo != 0 && productionNo == viewModel.CurrentProductionNo)
            {
                if (viewModel.HasAssignedCrew)
                {
                    // 생산 중: a live cycle is at stake — confirm before stopping.
                    confirmPopupFactory.Open(L(LocStopConfirm), onConfirm: StopProduction);
                }
                else
                {
                    // 생산 대기: not actually producing, so stop immediately with no prompt.
                    StopProduction();
                }
                return;
            }

            // Starting a DIFFERENT recipe. Client-side pre-flight: block a changeProduction the
            // go server/localbackend authority would reject (uncollected output on a switch to a DIFFERENT
            // recipe) with a ConstraintMessage toast, instead of round-tripping it into a
            // server-error toast. A null key = allowed.
            string blockKey = viewModel.GetChangeProductionBlockKey(productionNo);
            if (blockKey != null)
            {
                ToastMsg.Show(CmsLocalization.Get("ConstraintMessage", blockKey, blockKey));
                return;
            }

            // Material pre-flight: starting a recipe without enough materials shows the shared
            // "재료 부족" toast (CommonUI Loc_NotEnoughItem) and blocks the changeProduction — a
            // recipe with no materials would only sit idle, so warn rather than silently set it.
            if (!viewModel.HasEnoughMaterialsForProduction(productionNo))
            {
                ToastMsg.Show(L(LocNotEnoughItem));
                return;
            }

            viewModel.SelectRecipe(productionNo);
            SendChangeProduction(productionNo);
        }

        // Fire-and-forget changeProduction(0) — the 생산 중단 path shared by the 생산 중 (after
        // confirm) and 생산 대기 (immediate) presses. production_no → 0 stops the facility while
        // keeping any accrued output collectable (the backend keeps produced_production_no sticky).
        private async void StopProduction()
        {
            try
            {
                await viewModel.ChangeProductionAsync(0);
            }
            catch (Exception e)
            {
                Debug.LogError($"[ProductionPopupView] Stop production failed: {e}");
            }
        }

        // Fire-and-forget changeProduction(productionNo) — starting a newly-selected recipe.
        private async void SendChangeProduction(int productionNo)
        {
            try
            {
                await viewModel.ChangeProductionAsync(productionNo);
            }
            catch (Exception e)
            {
                Debug.LogError($"[ProductionPopupView] ChangeProduction failed: {e}");
            }
        }

        // 획득하기 press: collect the accrued output and celebrate the granted items in the
        // shared RewardPopup. produced_count resets via FacilityGetProducedItems →
        // FacilityUpdated → OnVmChanged (which disables the button), so nothing else here.
        private async void OnCollectClicked()
        {
            if (viewModel == null || collecting)
            {
                return;
            }

            // Client-side pre-flight: block a collect that would overflow settlement storage (the
            // server's storage-capacity gate would reject getProducedItems with the same effect)
            // and toast the localized reason from the ConstraintMessage table, instead of round-
            // tripping it into a server-error toast. See ProductionPopupViewModel.GetCollectBlockKey.
            string blockKey = viewModel.GetCollectBlockKey();
            if (blockKey != null)
            {
                ToastMsg.Show(CmsLocalization.Get("ConstraintMessage", blockKey, blockKey));
                return;
            }

            // Guard the in-flight window: disable the button immediately (visual feedback) and
            // gate re-entry so a rapid second tap cannot fire a second getProducedItems before the
            // first response disables the button via OnVmChanged.
            collecting = true;
            collectButton?.SetEnabled(false);
            IReadOnlyList<FS1.Views.Reward.RewardEntry> entries;
            try
            {
                entries = await viewModel.CollectAsync();
            }
            catch (Exception e)
            {
                Debug.LogError($"[ProductionPopupView] Collect failed: {e}");
                return;
            }
            finally
            {
                collecting = false;
                // Restore the real CanCollect state (false after a successful grant → stays disabled).
                UpdateCollectButton();
            }
            // RewardPopupFactory.Open no-ops on null/empty, so a zero-grant collect is safe.
            rewardPopupFactory.Open(entries);
        }

        private void UpdateCollectButton()
        {
            if (collectButton == null)
            {
                return;
            }
            collectButton.SetEnabled(viewModel != null && viewModel.CanCollect);
        }

        // Create the progress ticker once on the cached popup's stable root, then Resume here.
        // Re-creating per open would stack paused scheduled items on the reused root.
        private void StartProgressTick()
        {
            if (progressTick == null)
            {
                progressTick = root.schedule.Execute(UpdateProgress).Every(100);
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

        // Display-only repaint of the timer bar + count label from the VM's clock-driven
        // snapshot. No network here — the auto-settle tick (FacilityProductionTicker) owns the
        // actual AddProducedCount calls.
        private void UpdateProgress()
        {
            if (viewModel == null || timerBar == null)
            {
                return;
            }
            ProductionPopupViewModel.ProductionDisplay d = viewModel.GetProductionDisplay();
            if (!d.IsProducing)
            {
                // No active cycle → empty bar and a neutral placeholder (never "대기 중").
                timerBar.style.width = Length.Percent(0f);
                if (timerLabel != null)
                {
                    timerLabel.text = "--:--";
                }
                return;
            }
            // The bar fills toward the next cycle; the label is the live remaining-time countdown
            // of the current producing process (the produced count rides the 생산 완료 icon badge).
            timerBar.style.width = Length.Percent(d.Fraction * 100f);
            if (timerLabel != null)
            {
                timerLabel.text = DurationHms.Format(d.RemainingSec);
            }
        }

        // Bind/unbind the VM's Changed event. The VM owns the FacilityStore/ItemStore
        // subscriptions (Views never see Stores — CLIENT_RULE), raising Changed so the View
        // re-renders. Balanced via vmChangedAttached so the locale-recreate swap never leaks.
        private void AttachViewModel()
        {
            if (viewModel != null && !vmChangedAttached)
            {
                viewModel.Changed += OnVmChanged;
                vmChangedAttached = true;
            }
        }

        private void DetachViewModel()
        {
            if (viewModel != null && vmChangedAttached)
            {
                viewModel.Changed -= OnVmChanged;
                vmChangedAttached = false;
            }
        }

        // Store-change handler. The VM's dirty-kind bool says whether the COMPANION crew set
        // changed (true → rebuild the crew list) or only facility/item state did (false). Always
        // deferred so it never rebuilds a list synchronously inside a click event (see RequestRefresh).
        private void OnVmChanged(bool includeCompanions)
        {
            RequestRefresh(includeCompanions);
        }

        // Schedule a coalesced UI refresh for the NEXT frame. A list rebuild that destroys the
        // just-clicked button (recipe rows on 생산, companion rows on 배치) must never run
        // synchronously inside the click event: localbackend calls complete synchronously, so
        // the resulting store event + rebuild would execute while the button's Clickable still
        // holds the pointer capture. Destroying the captured element orphans the capture and
        // freezes all subsequent pointer input. Deferring one frame lets the click release
        // capture first. Multiple requests within a frame coalesce into one run.
        private void RequestRefresh(bool includeCompanions)
        {
            refreshCompanionsPending |= includeCompanions;
            if (root == null || refreshScheduled)
            {
                return;
            }
            refreshScheduled = true;
            root.schedule.Execute(RunScheduledRefresh);
        }

        private void RunScheduledRefresh()
        {
            refreshScheduled = false;
            bool rebuildCompanions = refreshCompanionsPending;
            refreshCompanionsPending = false;
            if (viewModel == null)
            {
                return;
            }
            // Rebuild the recipe rows when the running recipe OR the crew-assigned state changed
            // (either alters a row's 생산 / 생산 대기 / 생산 중 label), so an unrelated inventory
            // delta does not reset the user's scroll, but assigning a crew flips 생산 대기 → 생산 중
            // immediately. The card / assigned slot / collect button are cheap to refresh.
            int currentNo = viewModel.CurrentProductionNo;
            bool hasCrew = viewModel.HasAssignedCrew;
            if (currentNo != lastRenderedProductionNo || hasCrew != lastRenderedHasCrew)
            {
                lastRenderedProductionNo = currentNo;
                lastRenderedHasCrew = hasCrew;
                RebuildProductionList();
            }
            RefreshCompletedCard();
            RefreshAssignedSlot();
            UpdateCollectButton();
            // Only assign requests a companion rebuild — rebuilding it on every store change
            // would reset the companion-tab scroll on unrelated inventory deltas.
            if (rebuildCompanions)
            {
                BuildCompanionList();
            }
        }

        // ── Helpers ──────────────────────────────────────────────────────────────────

        private async UniTaskVoid LoadIconAsync(
            ItemIconView icon, string address, EItemGrade grade, int amount, bool showQuantity)
        {
            // No address = empty slot (keep the rarity box). A null CTS means the popup is
            // already closing (OnPopupClosed nulled it), so drop the load.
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
            if (ct.IsCancellationRequested || tex == null)
            {
                return;
            }
            icon.Bind(tex, grade, amount, 0, showQuantity);
        }

    }
}
