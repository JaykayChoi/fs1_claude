using System;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Popup;
using FS1.Core.UI;
using FS1.Core.Utility;
using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Game.World.Coords;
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
        private const string LocTable = "CommonUI";
        private const string LocNoMaterial = "Loc_Production_NoMaterial";

        private ProductionPopupViewModelFactory vmFactory;
        private IItemIconService iconService;

        private ProductionPopupViewModel viewModel;
        private FacilityId currentFacilityId;

        private Label titleLabel;
        private Button closeButton;
        private Label prodName;
        private VisualElement prodOutputs;
        private VisualElement companionAvatar;
        private Label companionName;
        private Label companionEmptyHint;
        private Button tabRecipes;
        private Button tabCompanions;
        private ScrollView panelRecipes;
        private ScrollView panelCompanions;

        // Cancels in-flight icon loads for the current open. Replaced on each open, so a
        // close (or re-open) can never bind a stale texture to a reused element.
        private CancellationTokenSource iconCts;
        // Drag-scroll manipulators are registered once (the view is cached and reused);
        // re-enabling on every open would stack duplicate manipulators.
        private bool scrollEnabled;

        [Inject]
        public void Construct(
            ProductionPopupViewModelFactory vmFactory,
            IItemIconService iconService)
        {
            this.vmFactory = vmFactory;
            this.iconService = iconService;
        }

        protected override void Awake()
        {
            base.Awake();
            FacilityClickHandler.RegisterUIDocument(UIDocument);
        }

        protected override void OnDestroy()
        {
            FacilityClickHandler.UnregisterUIDocument(UIDocument);
            base.OnDestroy();
        }

        public void OpenPopup(FacilityId facilityId)
        {
            currentFacilityId = facilityId;
            viewModel?.Dispose();
            viewModel = vmFactory.Create(facilityId);
            base.OpenPopup();
        }

        protected override void OnLocaleChanged()
        {
            // CMS text (facility name, item names) changed — rebuild the VM and the
            // text-bearing UI while the popup stays open.
            viewModel?.Dispose();
            viewModel = vmFactory.Create(currentFacilityId);
            RefreshHeader();
            RebuildProductionList();
            BuildCompanionList();
            RefreshCurrentProductionCard();
            RefreshAssignedSlot();
            // Rebuilt lists can be shorter than before the locale switch; without this the
            // cached panels keep their old scroll offset and render clipped/blank.
            ResetScrollOffsets();
        }

        protected override void OnPopupOpened()
        {
            QueryElements();
            SetupHandlers();
            iconCts = new CancellationTokenSource();

            RefreshHeader();
            RebuildProductionList();
            BuildCompanionList();
            RefreshCurrentProductionCard();
            RefreshAssignedSlot();
            SwitchTab("recipes");
            ResetScrollOffsets();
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
            RemoveHandlers();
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
            prodName = root.Q<Label>("production-popup__prod-name");
            prodOutputs = root.Q<VisualElement>("production-popup__prod-outputs");
            companionAvatar = root.Q<VisualElement>("production-popup__companion-avatar");
            companionName = root.Q<Label>("production-popup__companion-name");
            companionEmptyHint = root.Q<Label>("production-popup__companion-empty-hint");
            tabRecipes = root.Q<Button>("production-popup__tab-recipes");
            tabCompanions = root.Q<Button>("production-popup__tab-companions");
            panelRecipes = root.Q<ScrollView>("production-popup__panel-recipes");
            panelCompanions = root.Q<ScrollView>("production-popup__panel-companions");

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

            if (!scrollEnabled)
            {
                if (panelRecipes != null) ScrollViewDragScroll.Enable(panelRecipes, ScrollAxis.Vertical);
                if (panelCompanions != null) ScrollViewDragScroll.Enable(panelCompanions, ScrollAxis.Vertical);
                scrollEnabled = true;
            }
        }

        private void SetupHandlers()
        {
            if (closeButton != null) closeButton.clicked += RequestClose;
            if (tabRecipes != null) tabRecipes.clicked += OnTabRecipesClicked;
            if (tabCompanions != null) tabCompanions.clicked += OnTabCompanionsClicked;
        }

        private void RemoveHandlers()
        {
            if (closeButton != null) closeButton.clicked -= RequestClose;
            if (tabRecipes != null) tabRecipes.clicked -= OnTabRecipesClicked;
            if (tabCompanions != null) tabCompanions.clicked -= OnTabCompanionsClicked;
        }

        private void OnTabRecipesClicked() => SwitchTab("recipes");

        private void OnTabCompanionsClicked() => SwitchTab("companions");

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
            foreach (ProductionPopupViewModel.RecipeView recipe in viewModel.Recipes)
            {
                panelRecipes.Add(CreateRecipeRow(recipe));
            }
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
                    heroIn.Add(CreateIoSlot(material));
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
                heroOut.Add(CreateIoSlot(product));
            }
            content.Add(heroOut);

            item.Add(content);

            // Produce button (far right). "생산 중" for the facility's currently-selected
            // recipe, "생산" otherwise. Visual only this pass — no production mechanic yet.
            bool isProducing = recipe.No != 0 && recipe.No == viewModel.CurrentProductionNo;
            var btnProduce = new Button();
            btnProduce.AddToClassList("production-popup__btn-produce");
            if (isProducing)
            {
                btnProduce.AddToClassList("production-popup__btn-produce--busy");
            }
            btnProduce.text = isProducing ? "생산 중" : "생산";
            item.Add(btnProduce);

            return item;
        }

        // One item icon slot (material or product) backed by the shared ItemIconView. The
        // rarity border + quantity show immediately; the texture is swapped in async.
        private VisualElement CreateIoSlot(ProductionPopupViewModel.ItemSlot slot)
        {
            var wrap = new VisualElement();
            wrap.AddToClassList("production-popup__io-slot");

            var icon = new ItemIconView();
            icon.AddToClassList("item-icon--tile");
            icon.Bind(null, slot.Grade, slot.Amount, 0, showQuantity: true);
            // Pressing the icon shows the shared click-anchored tooltip.
            icon.EnableTooltip(slot.Name, slot.TypeText, slot.Description);
            wrap.Add(icon);

            LoadIconAsync(icon, slot.IconAddress, slot.Grade, slot.Amount, true).Forget();
            return wrap;
        }

        // ── Current-production card ──────────────────────────────────────────────────

        private void RefreshCurrentProductionCard()
        {
            if (prodOutputs == null)
            {
                return;
            }
            prodOutputs.Clear();

            ProductionPopupViewModel.RecipeView current = viewModel?.GetCurrentProduction();
            if (current == null)
            {
                if (prodName != null) prodName.text = "대기 중";
                return;
            }

            if (prodName != null) prodName.text = JoinProductNames(current);
            foreach (ProductionPopupViewModel.ItemSlot product in current.Products)
            {
                prodOutputs.Add(CreateIoSlot(product));
            }
        }

        private static string JoinProductNames(ProductionPopupViewModel.RecipeView recipe)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < recipe.Products.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }
                sb.Append(recipe.Products[i].Name);
            }
            return sb.ToString();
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
                return;
            }
            // The popup may have closed during the await (viewModel cleared on close).
            if (viewModel == null)
            {
                return;
            }
            BuildCompanionList();
            RefreshAssignedSlot();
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
