using UnityEngine;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.Popup;
using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Game.World.Coords;
using FS1.ViewModels.Main;
using VContainer;

namespace FS1.Views.Main
{
    public sealed class ProductionPopupView : PopupViewBase
    {
        private ProductionPopupViewModelFactory vmFactory;
        private ProductionPopupViewModel viewModel;
        private FacilityId currentFacilityId;

        private Label titleLabel;
        private Label subtitleLabel;
        private Button closeButton;
        private Label prodIconLabel;
        private Label prodCountBadge;
        private Label prodName;
        private Label prodCount;
        private VisualElement timerBar;
        private Label timerLabel;
        private Button btnCollect;
        private VisualElement companionAvatar;
        private Label companionAvatarLabel;
        private Label companionName;
        private Label companionBuff;
        private Label companionEmptyHint;
        private Button tabRecipes;
        private Button tabCompanions;
        private ScrollView panelRecipes;
        private ScrollView panelCompanions;

        private bool timerRunning;
        private float timerTotal = 900f;
        private float timerRemaining;
        private int assignedIndex = -1;

        [Inject]
        public void Construct(ProductionPopupViewModelFactory vmFactory)
        {
            this.vmFactory = vmFactory;
        }

        protected override void Awake()
        {
            base.Awake();
            FacilityClickHandler.RegisterUIDocument(UIDocument);
        }

        private void OnDestroy()
        {
            FacilityClickHandler.UnregisterUIDocument(UIDocument);
        }

        private void Update()
        {
            if (!timerRunning || timerRemaining <= 0f)
            {
                return;
            }
            timerRemaining -= Time.deltaTime;
            if (timerRemaining < 0f)
            {
                timerRemaining = 0f;
            }
            UpdateTimerDisplay();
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
            viewModel?.Dispose();
            viewModel = vmFactory.Create(currentFacilityId);
            RefreshHeader();
            RebuildProductionList();
        }

        protected override void OnPopupOpened()
        {
            QueryElements();
            RefreshHeader();
            SetupHandlers();
            RebuildProductionList();
            BuildCompanionList();
            RefreshCurrentProductionCard();
            SwitchTab("recipes");
            StartMockTimer();
            // Reset scroll positions — popup is cached and reused, scrollOffset
            // would otherwise carry over from the previous open.
            if (panelRecipes != null) panelRecipes.scrollOffset = Vector2.zero;
            if (panelCompanions != null) panelCompanions.scrollOffset = Vector2.zero;
        }

        protected override void OnPopupClosed()
        {
            RemoveHandlers();
            timerRunning = false;
            assignedIndex = -1;
            viewModel?.Dispose();
            viewModel = null;
        }

        private void QueryElements()
        {
            titleLabel = root.Q<Label>("production-popup__title");
            subtitleLabel = root.Q<Label>("production-popup__subtitle");
            closeButton = root.Q<Button>("production-popup__close-button");
            prodIconLabel = root.Q<Label>("production-popup__prod-icon-label");
            prodCountBadge = root.Q<Label>("production-popup__prod-count-badge");
            prodName = root.Q<Label>("production-popup__prod-name");
            prodCount = root.Q<Label>("production-popup__prod-count");
            timerBar = root.Q<VisualElement>("production-popup__timer-bar");
            timerLabel = root.Q<Label>("production-popup__timer-label");
            btnCollect = root.Q<Button>("production-popup__btn-collect");
            companionAvatar = root.Q<VisualElement>("production-popup__companion-avatar");
            companionAvatarLabel = root.Q<Label>("production-popup__companion-avatar-label");
            companionName = root.Q<Label>("production-popup__companion-name");
            companionBuff = root.Q<Label>("production-popup__companion-buff");
            companionEmptyHint = root.Q<Label>("production-popup__companion-empty-hint");
            tabRecipes = root.Q<Button>("production-popup__tab-recipes");
            tabCompanions = root.Q<Button>("production-popup__tab-companions");
            panelRecipes = root.Q<ScrollView>("production-popup__panel-recipes");
            panelCompanions = root.Q<ScrollView>("production-popup__panel-companions");

            // touchScrollBehavior = Elastic is set in production-popup-view.uxml.
            if (panelRecipes != null)
            {
                panelRecipes.verticalScrollerVisibility = ScrollerVisibility.Auto;
                panelRecipes.contentContainer.style.paddingTop = 14;
                panelRecipes.contentContainer.style.paddingBottom = 14;
                panelRecipes.contentContainer.style.paddingLeft = 22;
                panelRecipes.contentContainer.style.paddingRight = 22;
            }
            if (panelCompanions != null)
            {
                panelCompanions.verticalScrollerVisibility = ScrollerVisibility.Auto;
                panelCompanions.contentContainer.style.paddingTop = 14;
                panelCompanions.contentContainer.style.paddingBottom = 14;
                panelCompanions.contentContainer.style.paddingLeft = 22;
                panelCompanions.contentContainer.style.paddingRight = 22;
            }
        }

        private void SetupHandlers()
        {
            if (closeButton != null) closeButton.clicked += RequestClose;
            if (tabRecipes != null) tabRecipes.clicked += OnTabRecipesClicked;
            if (tabCompanions != null) tabCompanions.clicked += OnTabCompanionsClicked;
            if (panelRecipes != null) EnableDragScroll(panelRecipes);
            if (panelCompanions != null) EnableDragScroll(panelCompanions);
        }

        private void RemoveHandlers()
        {
            if (closeButton != null) closeButton.clicked -= RequestClose;
            if (tabRecipes != null) tabRecipes.clicked -= OnTabRecipesClicked;
            if (tabCompanions != null) tabCompanions.clicked -= OnTabCompanionsClicked;
        }

        private static void EnableDragScroll(ScrollView scrollView)
        {
            Vector2 pointerStart = Vector2.zero;
            float scrollStart = 0f;
            bool tracking = false;
            bool dragging = false;
            const float dragThreshold = 8f;

            float MaxScroll()
            {
                float contentH = scrollView.contentContainer.layout.height;
                float viewportH = scrollView.contentViewport.layout.height;
                return Mathf.Max(0f, contentH - viewportH);
            }

            scrollView.RegisterCallback<PointerDownEvent>(e =>
            {
                // Touch input is handled by ScrollView's native scrolling
                // (touch-scroll-type="Elastic" in UXML). The custom path covers
                // mouse-drag-to-scroll for desktop only.
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch) return;
                pointerStart = e.position;
                scrollStart = scrollView.scrollOffset.y;
                tracking = true;
                dragging = false;
            }, TrickleDown.TrickleDown);

            scrollView.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!tracking) return;
                float dy = pointerStart.y - e.position.y;
                if (!dragging && Mathf.Abs(dy) > dragThreshold)
                {
                    dragging = true;
                    // Capture the pointer so PointerUp is always delivered here,
                    // even when the pointer moves outside the panel/backdrop.
                    // This prevents backdrop ClickEvent from firing at drag end.
                    scrollView.CapturePointer(e.pointerId);
                }
                if (dragging)
                {
                    // Clamp to valid content range — otherwise an under-filled
                    // ScrollView allows free over-scroll that never snaps back.
                    float target = Mathf.Clamp(scrollStart + dy, 0f, MaxScroll());
                    scrollView.scrollOffset = new Vector2(0f, target);
                    e.StopPropagation();
                }
            }, TrickleDown.TrickleDown);

            scrollView.RegisterCallback<PointerUpEvent>(e =>
            {
                if (dragging)
                {
                    if (scrollView.HasPointerCapture(e.pointerId))
                        scrollView.ReleasePointer(e.pointerId);
                    // Final clamp after release in case layout shifted mid-drag.
                    scrollView.scrollOffset = new Vector2(
                        0f, Mathf.Clamp(scrollView.scrollOffset.y, 0f, MaxScroll()));
                    // Stop propagation so backdrop never sees this PointerUp
                    // and its ClickEvent (→ RequestClose) cannot fire.
                    e.StopPropagation();
                }
                tracking = false;
                dragging = false;
            }, TrickleDown.TrickleDown);

            scrollView.RegisterCallback<PointerCancelEvent>(e =>
            {
                if (scrollView.HasPointerCapture(e.pointerId))
                    scrollView.ReleasePointer(e.pointerId);
                tracking = false;
                dragging = false;
            }, TrickleDown.TrickleDown);

            // If capture is lost externally (e.g. another element steals it), reset state.
            scrollView.RegisterCallback<PointerCaptureOutEvent>(e =>
            {
                tracking = false;
                dragging = false;
            });
        }

        private void OnTabRecipesClicked() => SwitchTab("recipes");

        private void OnTabCompanionsClicked() => SwitchTab("companions");

        private void RefreshHeader()
        {
            if (viewModel == null)
            {
                return;
            }
            if (titleLabel != null)
            {
                titleLabel.text = viewModel.FacilityName;
            }
        }

        private void SwitchTab(string tab)
        {
            bool isRecipes = tab == "recipes";
            tabRecipes?.EnableInClassList("production-popup__tab--active", isRecipes);
            tabCompanions?.EnableInClassList("production-popup__tab--active", !isRecipes);
            panelRecipes?.EnableInClassList("hidden", !isRecipes);
            panelCompanions?.EnableInClassList("hidden", isRecipes);
        }

        private void RefreshCurrentProductionCard()
        {
            if (viewModel == null || viewModel.Recipes.Count == 0)
            {
                if (prodName != null) prodName.text = "대기 중";
                prodCountBadge?.AddToClassList("hidden");
                if (prodCount != null) prodCount.text = "";
                if (prodIconLabel != null) prodIconLabel.text = "";
                return;
            }

            ProductionPopupViewModel.RecipeModel recipe = viewModel.Recipes[0];
            if (prodIconLabel != null) prodIconLabel.text = "🍹";
            if (prodName != null) prodName.text = recipe.ProductName;
            if (prodCountBadge != null)
            {
                prodCountBadge.text = $"×{recipe.ProductAmount}";
                prodCountBadge.RemoveFromClassList("hidden");
            }
            if (prodCount != null) prodCount.text = $"생산 완료 {recipe.ProductAmount}개";
        }

        private void StartMockTimer()
        {
            timerTotal = 900f;
            timerRemaining = timerTotal * 0.68f;
            timerRunning = true;
            UpdateTimerDisplay();
        }

        private void UpdateTimerDisplay()
        {
            if (timerBar == null || timerLabel == null)
            {
                return;
            }
            float progress = timerTotal > 0f ? (timerTotal - timerRemaining) / timerTotal : 1f;
            timerBar.style.width = Length.Percent(progress * 100f);

            if (timerRemaining <= 0f)
            {
                timerLabel.text = "완료!";
                timerRunning = false;
            }
            else
            {
                int remaining = Mathf.CeilToInt(timerRemaining);
                timerLabel.text = $"{remaining / 60}:{remaining % 60:D2}";
            }
        }

        private void RebuildProductionList()
        {
            if (panelRecipes == null || viewModel == null)
            {
                return;
            }
            panelRecipes.Clear();

            for (int i = 0; i < viewModel.Recipes.Count; i++)
            {
                panelRecipes.Add(CreateProdItem(viewModel.Recipes[i], i == 0));
            }

            foreach (ProductionPopupViewModel.RecipeStub stub in ProductionPopupViewModel.ExtraRecipes)
            {
                panelRecipes.Add(CreateMockProdItem(stub));
            }
        }

        private VisualElement CreateMockProdItem(ProductionPopupViewModel.RecipeStub stub)
        {
            var item = new VisualElement();
            item.AddToClassList("production-popup__prod-item");

            var iconWrap = new VisualElement();
            iconWrap.AddToClassList("production-popup__prod-item-icon");
            var iconLabel = new Label(stub.Icon);
            iconLabel.AddToClassList("production-popup__prod-item-icon-label");
            iconWrap.Add(iconLabel);
            item.Add(iconWrap);

            var main = new VisualElement();
            main.AddToClassList("production-popup__prod-item-main");

            var nameLabel = new Label(stub.Name);
            nameLabel.AddToClassList("production-popup__prod-item-name");
            main.Add(nameLabel);

            var timeLabel = new Label($"⏱ {FormatDuration(stub.DurationSec)}");
            timeLabel.AddToClassList("production-popup__prod-time");
            main.Add(timeLabel);

            item.Add(main);

            var btnProduce = new Button();
            btnProduce.AddToClassList("production-popup__btn-produce");
            btnProduce.text = "생산";
            item.Add(btnProduce);

            return item;
        }

        private VisualElement CreateProdItem(ProductionPopupViewModel.RecipeModel recipe, bool isActive)
        {
            var item = new VisualElement();
            item.AddToClassList("production-popup__prod-item");
            if (isActive)
            {
                item.AddToClassList("production-popup__prod-item--active");
            }

            var iconWrap = new VisualElement();
            iconWrap.AddToClassList("production-popup__prod-item-icon");
            var iconLabel = new Label("🍹");
            iconLabel.AddToClassList("production-popup__prod-item-icon-label");
            iconWrap.Add(iconLabel);
            item.Add(iconWrap);

            var main = new VisualElement();
            main.AddToClassList("production-popup__prod-item-main");

            var nameLabel = new Label(recipe.ProductName);
            nameLabel.AddToClassList("production-popup__prod-item-name");
            main.Add(nameLabel);

            string timeText = FormatDuration(recipe.DurationSec);
            var timeLabel = new Label($"⏱ {timeText}");
            timeLabel.AddToClassList("production-popup__prod-time");
            main.Add(timeLabel);

            var ingredients = new VisualElement();
            ingredients.AddToClassList("production-popup__prod-ingredients");
            foreach ((string matName, int matAmount) in recipe.Materials)
            {
                var ingEl = new VisualElement();
                ingEl.AddToClassList("production-popup__ingredient");
                var ingLabel = new Label(matName);
                ingLabel.AddToClassList("production-popup__ingredient-label");
                var ingQty = new Label($"×{matAmount}");
                ingQty.AddToClassList("production-popup__ingredient-qty");
                ingEl.Add(ingLabel);
                ingEl.Add(ingQty);
                ingredients.Add(ingEl);
            }
            main.Add(ingredients);
            item.Add(main);

            var btnProduce = new Button();
            btnProduce.AddToClassList("production-popup__btn-produce");
            btnProduce.text = isActive ? "생산 중" : "생산";
            item.Add(btnProduce);

            return item;
        }

        private static string FormatDuration(int seconds)
        {
            int totalMinutes = seconds / 60;
            if (totalMinutes >= 60)
            {
                int hours = totalMinutes / 60;
                int minutes = totalMinutes % 60;
                return minutes > 0 ? $"{hours}시간 {minutes}분" : $"{hours}시간";
            }
            if (totalMinutes > 0)
            {
                return $"{totalMinutes}분";
            }
            return $"{seconds}초";
        }

        private void BuildCompanionList()
        {
            if (panelCompanions == null)
            {
                return;
            }
            panelCompanions.Clear();

            for (int i = 0; i < ProductionPopupViewModel.Companions.Count; i++)
            {
                panelCompanions.Add(CreateCompanionItem(ProductionPopupViewModel.Companions[i], i));
            }
        }

        private VisualElement CreateCompanionItem(ProductionPopupViewModel.CompanionStub companion, int index)
        {
            var item = new VisualElement();
            item.AddToClassList("production-popup__companion-item");
            if (index == assignedIndex)
            {
                item.AddToClassList("production-popup__companion-item--assigned");
            }

            var avatar = new VisualElement();
            avatar.AddToClassList("production-popup__companion-item-avatar");
            var avatarLabel = new Label(companion.Icon);
            avatarLabel.AddToClassList("production-popup__companion-item-avatar-label");
            avatar.Add(avatarLabel);
            item.Add(avatar);

            var info = new VisualElement();
            info.AddToClassList("production-popup__companion-item-info");
            var nameLabel = new Label(companion.Name);
            nameLabel.AddToClassList("production-popup__companion-item-name");
            var buffLabel = new Label(companion.Buff);
            buffLabel.AddToClassList("production-popup__companion-item-buff");
            info.Add(nameLabel);
            info.Add(buffLabel);
            item.Add(info);

            var actions = new VisualElement();
            actions.AddToClassList("production-popup__companion-item-actions");

            var rarityLabel = new Label(companion.Rarity);
            rarityLabel.AddToClassList("production-popup__rarity");
            rarityLabel.AddToClassList(GetRarityModifierClass(companion.Rarity));
            actions.Add(rarityLabel);

            bool isAssigned = index == assignedIndex;
            var btnAssign = new Button();
            btnAssign.AddToClassList("production-popup__btn-assign");
            if (isAssigned)
            {
                btnAssign.AddToClassList("production-popup__btn-assign--assigned");
            }
            btnAssign.text = isAssigned ? "배치 해제" : "배치";
            btnAssign.clicked += () => OnAssignClicked(index);
            actions.Add(btnAssign);

            item.Add(actions);
            return item;
        }

        private static string GetRarityModifierClass(string rarity)
        {
            switch (rarity)
            {
                case "RARE":
                    return "production-popup__rarity--rare";
                case "EPIC":
                    return "production-popup__rarity--epic";
                default:
                    return "production-popup__rarity--common";
            }
        }

        private void OnAssignClicked(int index)
        {
            if (assignedIndex == index)
            {
                assignedIndex = -1;
                ClearCompanionSlot();
            }
            else
            {
                assignedIndex = index;
                SetCompanionSlot(ProductionPopupViewModel.Companions[index]);
            }
            BuildCompanionList();
        }

        private void SetCompanionSlot(ProductionPopupViewModel.CompanionStub companion)
        {
            if (companionAvatarLabel != null) companionAvatarLabel.text = companion.Icon;
            companionAvatar?.RemoveFromClassList("production-popup__companion-avatar--empty");
            if (companionName != null)
            {
                companionName.text = companion.Name;
                companionName.RemoveFromClassList("hidden");
            }
            if (companionBuff != null)
            {
                companionBuff.text = companion.Buff;
                companionBuff.RemoveFromClassList("hidden");
            }
            companionEmptyHint?.AddToClassList("hidden");
        }

        private void ClearCompanionSlot()
        {
            if (companionAvatarLabel != null) companionAvatarLabel.text = "+";
            companionAvatar?.AddToClassList("production-popup__companion-avatar--empty");
            if (companionName != null)
            {
                companionName.text = "";
                companionName.AddToClassList("hidden");
            }
            if (companionBuff != null)
            {
                companionBuff.text = "";
                companionBuff.AddToClassList("hidden");
            }
            companionEmptyHint?.RemoveFromClassList("hidden");
        }
    }
}
