using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Cysharp.Threading.Tasks;
using UnityEngine.InputSystem;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.DI;
using FS1.Core.Navigation;
using FS1.Core.Popup;
using FS1.Core.Toast;
using FS1.Factories;
using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Game.World.Coords;
using FS1.Models;
using FS1.Models.Application;
using FS1.ViewModels.Main;
using VContainer;

namespace FS1.Views.Main
{
    public sealed class MainView : HudViewBase
    {
        private struct CatalogItem
        {
            public string Name;
            public int CostAmount;
            public int Quantity;
            // TEMP: Facility CMS의 Sprite 필드를 아이콘으로 임시 사용. 추후 전용 UI 아이콘으로 교체 예정.
            public Texture2D FacilityTexture;
            public Texture2D PriceIconTexture;
        }

        private const string FacilityTexturePath = "Art/Facility/";
        private const string ItemTexturePath = "Art/Items/";

        private MainViewModel viewModel;

        [SerializeField]
        private LocalizedString storageLabel;

        private string currentStorageDisplay = "Storage";
        private bool wasBuildCatalogOpen;
        private bool isBuying;

        private PopupManager popupManager;
        private HudManager hudManager;
        private ProductionPopupFactory popupFactory;
        private IGameSceneService gameScene;
        private IInteractionState interaction;
        private IReadOnlyFacilityEditState facilityEditState;


        // Profile
        private Label avatarInitial;
        private Label profileName;
        private VisualElement xpFill;

        // Quest
        private Label questGoal;
        private Label questSub;

        // Top-right buttons
        private Button unfoldButton;
        private Button eventButton;
        private Button mailButton;
        private Button invenButton;
        private Button extraMenuButton;

        // Chat
        private VisualElement chatPanel;
        private Button chatSendButton;

        // Construct button and scene navigation buttons
        private Button constructButton;
        private Button oceanButton;
        private Button homesteadButton;
        private Button portListButton;
        private VisualElement harvestAllCol;
        private VisualElement constructCol;
        private VisualElement oceanCol;
        private VisualElement homesteadCol;
        private VisualElement portListCol;

        // New chat / expand-row fields
        private Button chatToggleButton;
        private Button chatChannelButton;
        private VisualElement chatChannelDropdown;
        private Label chatChannelLabel;
        private VisualElement chatMsgsContainer;
        private int chatStage = 2; // 2=normal(default) → 3=collapsed → 1=expanded → 2
        private VisualElement expandRow;
        private Label unfoldLabel;

        // Build catalog
        private VisualElement buildCatalogPanel;
        private Button buildCatalogBackButton;
        private VisualElement buildCatalogCatList;
        private VisualElement buildCatalogList;
        private ScrollView buildCatalogItemScroll;
        private int selectedCategoryIndex;
        private List<EConstructCategory> buildCatalogCategories;

        private struct MainViewShortcut
        {
            public bool IsBuildCatalogOpen;
            public int SelectedCategoryIndex;
        }

        [Inject]
        public void Construct(MainViewModel viewModel, PopupManager popupManager, HudManager hudManager, ProductionPopupFactory popupFactory, IGameSceneService gameScene, IInteractionState interaction, IReadOnlyFacilityEditState facilityEditState)
        {
            this.viewModel = viewModel;
            this.popupManager = popupManager;
            this.hudManager = hudManager;
            this.popupFactory = popupFactory;
            this.gameScene = gameScene;
            this.interaction = interaction;
            this.facilityEditState = facilityEditState;
        }

        private void Awake()
        {
            base.Awake();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        protected override void OnLocaleChanged()
        {
            if (buildCatalogCatList == null)
            {
                return;
            }
            PopulateBuildCatalog();
        }

        private void Start()
        {
            if (viewModel == null || popupManager == null || hudManager == null || popupFactory == null)
            {
                Debug.LogError("[MainView] Dependencies were not injected. MainView must be created by VContainer (RegisterComponentInNewPrefab).");
                enabled = false;
                return;
            }

            hudManager.SetRoot(this);
            FacilityClickHandler.FacilityClicked += OnFacilityClicked;
            FacilityClickHandler.RegisterUIDocument(GetComponent<UIDocument>());
            QueryElements();
            BindEvents();
            RefreshAll();

            if (storageLabel != null)
            {
                storageLabel.StringChanged += OnStorageLabelChanged;
                storageLabel.RefreshString();
            }
            else
            {
                Debug.LogWarning("[MainView] storageLabel LocalizedString not assigned in Inspector.");
            }

            PopulateBuildCatalog();
            if (buildCatalogItemScroll != null)
            {
                SetupDragScroll(buildCatalogItemScroll);
            }
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            FacilityClickHandler.FacilityClicked -= OnFacilityClicked;
            FacilityClickHandler.UnregisterUIDocument(GetComponent<UIDocument>());
            UnbindEvents();
            if (storageLabel != null)
            {
                storageLabel.StringChanged -= OnStorageLabelChanged;
            }
        }

        private void Update()
        {
            if (Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                return;
            }

            if (popupManager != null && popupManager.HandleBackButton())
            {
                return;
            }

            if (hudManager != null && hudManager.HandleBackButton())
            {
                return;
            }

            viewModel.ToggleMenu();
        }

        protected override void OnEnterHud(object shortcut)
        {
            if (shortcut is MainViewShortcut s)
            {
                viewModel.RestoreBuildCatalogOpen(s.IsBuildCatalogOpen);
                selectedCategoryIndex = s.SelectedCategoryIndex;
                OnBuildCatalogOpenChanged(s.IsBuildCatalogOpen);
            }
        }

        protected override object OnLeaveHud()
        {
            return new MainViewShortcut
            {
                IsBuildCatalogOpen = viewModel.IsBuildCatalogOpen.Value,
                SelectedCategoryIndex = selectedCategoryIndex,
            };
        }

        public override bool OnBackRequested()
        {
            if (viewModel.IsBuildCatalogOpen.Value)
            {
                viewModel.OnBuildCatalogBackClicked();
                return true;
            }
            return false;
        }

        private void OnFacilityClicked(FacilityId facilityId)
        {
            if (facilityEditState != null && facilityEditState.IsEditing.Value)
            {
                return;
            }
            popupFactory.Open(facilityId);
        }

        private void QueryElements()
        {
            avatarInitial = root.Q<Label>("main-hud__avatar-initial");
            profileName = root.Q<Label>("main-hud__profile-name");
            xpFill = root.Q<VisualElement>("main-hud__xp-fill");

            questGoal = root.Q<Label>("main-hud__quest-goal");
            questSub = root.Q<Label>("main-hud__quest-sub");

            unfoldButton = root.Q<Button>("main-hud__unfold-button");
            eventButton = root.Q<Button>("main-hud__event-button");
            mailButton = root.Q<Button>("main-hud__mail-button");
            invenButton = root.Q<Button>("main-hud__inven-button");
            extraMenuButton = root.Q<Button>("main-hud__extra-menu-button");

            chatPanel = root.Q<VisualElement>("main-hud__chat");
            chatSendButton = root.Q<Button>("main-hud__chat-send");
            constructButton = root.Q<Button>("main-hud__construct-button");
            oceanButton = root.Q<Button>("main-hud__ocean-button");
            homesteadButton = root.Q<Button>("main-hud__homestead-button");
            portListButton = root.Q<Button>("main-hud__port-list-button");
            harvestAllCol = root.Q<VisualElement>("main-hud__harvest-all-col");
            constructCol = root.Q<VisualElement>("main-hud__construct-col");
            oceanCol = root.Q<VisualElement>("main-hud__ocean-col");
            homesteadCol = root.Q<VisualElement>("main-hud__homestead-col");
            portListCol = root.Q<VisualElement>("main-hud__port-list-col");

            chatToggleButton    = root.Q<Button>("main-hud__chat-toggle");
            chatChannelButton   = root.Q<Button>("main-hud__chat-channel-btn");
            chatChannelDropdown = root.Q<VisualElement>("main-hud__chat-channel-dropdown");
            chatChannelLabel    = root.Q<Label>("main-hud__chat-channel-label");
            chatMsgsContainer   = root.Q<VisualElement>("main-hud__chat-msgs");
            expandRow           = root.Q<VisualElement>("main-hud__expand-row");
            unfoldLabel         = root.Q<Label>("main-hud__unfold-label");

            WireChannelDropdown();

            buildCatalogPanel = root.Q<VisualElement>("main-hud__build-catalog");
            buildCatalogBackButton = root.Q<Button>("main-hud__build-catalog-back");
            buildCatalogCatList = root.Q<VisualElement>("main-hud__build-catalog-cat-list");
            buildCatalogList = root.Q<VisualElement>("main-hud__build-catalog-list");
            buildCatalogItemScroll = root.Q<ScrollView>("main-hud__build-catalog-item-scroll");
        }

        private void BindEvents()
        {
            if (unfoldButton != null) unfoldButton.clicked += viewModel.OnUnfoldClicked;
            if (eventButton != null) eventButton.clicked += viewModel.OnEventClicked;
            if (mailButton != null) mailButton.clicked += viewModel.OnMailClicked;
            if (invenButton != null) invenButton.clicked += viewModel.OnInvenClicked;
            if (extraMenuButton != null) extraMenuButton.clicked += viewModel.ToggleMenu;
            if (constructButton != null) constructButton.clicked += viewModel.OnConstructClicked;
            if (oceanButton != null) oceanButton.clicked += OnOceanButtonClicked;
            if (homesteadButton != null) homesteadButton.clicked += OnHomesteadButtonClicked;
            if (portListButton != null) portListButton.clicked += OnPortListButtonClicked;
            if (chatSendButton != null) chatSendButton.clicked += viewModel.OnChatSendClicked;
            if (chatToggleButton != null) chatToggleButton.clicked += OnChatToggleClicked;
            if (chatChannelButton != null) chatChannelButton.clicked += OnChatChannelButtonClicked;
            viewModel.IsExpandRowOpen.ValueChanged += OnExpandRowOpenChanged;
            if (buildCatalogBackButton != null) buildCatalogBackButton.clicked += viewModel.OnBuildCatalogBackClicked;

            viewModel.PlayerName.ValueChanged += OnPlayerNameChanged;
            viewModel.XpProgress.ValueChanged += OnXpProgressChanged;
            viewModel.QuestGoal.ValueChanged += OnQuestGoalChanged;
            viewModel.QuestSub.ValueChanged += OnQuestSubChanged;
            viewModel.IsBuildCatalogOpen.ValueChanged += OnBuildCatalogOpenChanged;
            viewModel.StorageVersion.ValueChanged += OnStorageVersionChanged;
        }

        private void UnbindEvents()
        {
            if (viewModel == null)
            {
                return;
            }

            if (unfoldButton != null) unfoldButton.clicked -= viewModel.OnUnfoldClicked;
            if (eventButton != null) eventButton.clicked -= viewModel.OnEventClicked;
            if (mailButton != null) mailButton.clicked -= viewModel.OnMailClicked;
            if (invenButton != null) invenButton.clicked -= viewModel.OnInvenClicked;
            if (extraMenuButton != null) extraMenuButton.clicked -= viewModel.ToggleMenu;
            if (constructButton != null) constructButton.clicked -= viewModel.OnConstructClicked;
            if (oceanButton != null) oceanButton.clicked -= OnOceanButtonClicked;
            if (homesteadButton != null) homesteadButton.clicked -= OnHomesteadButtonClicked;
            if (portListButton != null) portListButton.clicked -= OnPortListButtonClicked;
            if (chatSendButton != null) chatSendButton.clicked -= viewModel.OnChatSendClicked;
            if (chatToggleButton != null) chatToggleButton.clicked -= OnChatToggleClicked;
            if (chatChannelButton != null) chatChannelButton.clicked -= OnChatChannelButtonClicked;
            viewModel.IsExpandRowOpen.ValueChanged -= OnExpandRowOpenChanged;
            if (buildCatalogBackButton != null) buildCatalogBackButton.clicked -= viewModel.OnBuildCatalogBackClicked;

            if (viewModel != null)
            {
                viewModel.PlayerName.ValueChanged -= OnPlayerNameChanged;
                viewModel.XpProgress.ValueChanged -= OnXpProgressChanged;
                viewModel.QuestGoal.ValueChanged -= OnQuestGoalChanged;
                viewModel.QuestSub.ValueChanged -= OnQuestSubChanged;
                viewModel.IsBuildCatalogOpen.ValueChanged -= OnBuildCatalogOpenChanged;
                viewModel.StorageVersion.ValueChanged -= OnStorageVersionChanged;
            }
        }

        private void RefreshAll()
        {
            OnPlayerNameChanged(viewModel.PlayerName.Value);
            OnXpProgressChanged(viewModel.XpProgress.Value);
            OnQuestGoalChanged(viewModel.QuestGoal.Value);
            OnQuestSubChanged(viewModel.QuestSub.Value);
            OnBuildCatalogOpenChanged(viewModel.IsBuildCatalogOpen.Value);
            RefreshNavigationButtonVisibility();
        }

        private void OnPlayerNameChanged(string value)
        {
            if (profileName != null) profileName.text = value;
            if (avatarInitial != null && value.Length > 0)
            {
                avatarInitial.text = value[0].ToString().ToUpper();
            }
        }

        private void OnXpProgressChanged(float progress)
        {
            if (xpFill != null)
            {
                xpFill.style.width = Length.Percent(Mathf.Clamp01(progress) * 100f);
            }
        }

        private void OnQuestGoalChanged(string value)
        {
            if (questGoal != null) questGoal.text = value;
        }

        private void OnQuestSubChanged(string value)
        {
            if (questSub != null) questSub.text = value;
        }

        private void PopulateBuildCatalog()
        {
            if (buildCatalogCatList == null || buildCatalogList == null)
            {
                return;
            }

            int previousIndex = selectedCategoryIndex;

            buildCatalogCatList.Clear();
            buildCatalogCategories = new List<EConstructCategory>();

            // Storage tab (always leftmost, sentinel index 0).
            Button storageTab = CreateCategoryTab(currentStorageDisplay, false);
            storageTab.clicked += () => SelectCategory(0);
            buildCatalogCatList.Add(storageTab);

            // EConstructCategory tabs at indices 1..N.
            int catalogIndex = 1;
            foreach (EConstructCategory cat in Enum.GetValues(typeof(EConstructCategory)))
            {
                if (cat == EConstructCategory.None || cat == EConstructCategory.Max)
                {
                    continue;
                }

                string displayName = CmsEx.GetLocalizedEnumText(nameof(EConstructCategory), (int)cat);
                if (string.IsNullOrEmpty(displayName))
                {
                    displayName = cat.ToString();
                }

                int captured = catalogIndex;
                Button tab = CreateCategoryTab(displayName, false);
                tab.clicked += () => SelectCategory(captured);
                buildCatalogCatList.Add(tab);
                buildCatalogCategories.Add(cat);
                catalogIndex++;
            }

            // Preserve current selection across rebuild (locale change must NOT reset selection).
            int restored = Mathf.Clamp(previousIndex, 0, buildCatalogCatList.childCount - 1);
            selectedCategoryIndex = -1;
            SelectCategory(restored);
        }

        private void UpdateStorageTabLabelOnly()
        {
            if (buildCatalogCatList == null || buildCatalogCatList.childCount == 0)
            {
                return;
            }
            VisualElement storageTab = buildCatalogCatList.ElementAt(0);
            Label label = storageTab.Q<Label>(className: "build-catalog-tab__label");
            if (label != null)
            {
                label.text = currentStorageDisplay;
            }
        }

        private void OnStorageLabelChanged(string value)
        {
            currentStorageDisplay = value;
            UpdateStorageTabLabelOnly();
        }

        private void ApplyDefaultSelection()
        {
            bool hasInventory = viewModel != null
                && viewModel.Facilities.Any(f => f.State == EFacilityState.Inventory);
            int target = hasInventory ? 0 : 1;
            if (buildCatalogCatList == null || buildCatalogCatList.childCount <= target)
            {
                target = 0;
            }

            if (target == selectedCategoryIndex)
            {
                RebuildItems(selectedCategoryIndex);
                return;
            }

            SelectCategory(target);
        }

        private void SelectCategory(int index)
        {
            if (index == selectedCategoryIndex)
            {
                return;
            }

            if (selectedCategoryIndex >= 0 && selectedCategoryIndex < buildCatalogCatList.childCount)
            {
                VisualElement prevTab = buildCatalogCatList.ElementAt(selectedCategoryIndex);
                prevTab.RemoveFromClassList("build-catalog-tab--selected");
            }

            selectedCategoryIndex = index;

            if (selectedCategoryIndex >= 0 && selectedCategoryIndex < buildCatalogCatList.childCount)
            {
                VisualElement nextTab = buildCatalogCatList.ElementAt(selectedCategoryIndex);
                nextTab.AddToClassList("build-catalog-tab--selected");
            }

            RebuildItems(selectedCategoryIndex);
        }

        private void RebuildItems(int categoryIndex)
        {
            buildCatalogList.Clear();

            if (categoryIndex == 0)
            {
                RebuildStorageItems();
                return;
            }

            int catIdx = categoryIndex - 1;
            if (buildCatalogCategories == null || catIdx < 0 || catIdx >= buildCatalogCategories.Count)
            {
                return;
            }

            EConstructCategory cat = buildCatalogCategories[catIdx];
            if (!CmsEx.FacilitiesByCategory.TryGetValue(cat, out List<CmsFacilityRow> facilities))
            {
                return;
            }

            foreach (CmsFacilityRow facility in facilities)
            {
                VisualElement card = CreateItemCard(BuildCatalogItem(facility), false);
                CmsFacilityRow capturedFacility = facility;
                card.RegisterCallback<ClickEvent>(_ => OnFacilityCardClicked(capturedFacility));
                buildCatalogList.Add(card);
            }
        }

        private void RebuildStorageItems()
        {
            var grouped = viewModel.Facilities
                .Where(f => f.State == EFacilityState.Inventory)
                .GroupBy(f => f.No);

            foreach (var group in grouped)
            {
                if (!CmsEx.FacilityByNo.TryGetValue((int)group.Key.Value, out CmsFacilityRow row))
                {
                    continue;
                }
                CatalogItem item = BuildCatalogItem(row);
                item.Quantity = group.Count();
                VisualElement card = CreateItemCard(item, true);
                FacilityId firstId = group.First().Id;
                card.RegisterCallback<ClickEvent>(_ =>
                    FacilityClickHandler.NotifyInventoryPlacementRequested(firstId));
                buildCatalogList.Add(card);
            }
        }

        private static CatalogItem BuildCatalogItem(CmsFacilityRow facility)
        {
            string name = facility.ItemNoRow?.Name ?? string.Empty;

            // TEMP: MaterialItemAmounts 배열의 첫 번째 원소를 가격으로 사용. 추후 다수 재료 지원 예정.
            bool hasMaterial = facility.MaterialItemNosRows != null && facility.MaterialItemNosRows.Count > 0;
            int costAmount = hasMaterial ? facility.MaterialItemAmounts[0] : 0;

            // TEMP: Facility CMS의 Sprite 필드를 아이콘으로 임시 사용. 추후 전용 UI 아이콘으로 교체 예정.
            // 애니메이션 시설물은 {sprite} 경로에 AnimatorController만 있고 Texture2D가 없으므로
            // {sprite}_1 (첫 프레임)을 폴백으로 시도한다.
            Texture2D facilityTexture = null;
            if (!string.IsNullOrEmpty(facility.Sprite))
            {
                facilityTexture = Resources.Load<Texture2D>(FacilityTexturePath + facility.Sprite)
                    ?? Resources.Load<Texture2D>(FacilityTexturePath + facility.Sprite + "_1");
            }

            // TEMP: 가격 아이콘은 첫 번째 재료 아이템의 Image를 사용. 추후 다수 재료 지원 예정.
            Texture2D priceIconTexture = hasMaterial && !string.IsNullOrEmpty(facility.MaterialItemNosRows[0].Image)
                ? Resources.Load<Texture2D>(ItemTexturePath + facility.MaterialItemNosRows[0].Image)
                : null;

            return new CatalogItem
            {
                Name = name,
                CostAmount = costAmount,
                FacilityTexture = facilityTexture,
                PriceIconTexture = priceIconTexture,
            };
        }

        private static Button CreateCategoryTab(string displayName, bool selected)
        {
            var tab = new Button();
            tab.AddToClassList("build-catalog-tab");
            if (selected)
            {
                tab.AddToClassList("build-catalog-tab--selected");
            }

            var label = new Label(displayName);
            label.AddToClassList("build-catalog-tab__label");

            tab.Add(label);
            return tab;
        }

        private static VisualElement CreateItemCard(CatalogItem item, bool isStorage)
        {
            var card = new VisualElement();
            card.AddToClassList("build-catalog-card");

            var iconWrap = new VisualElement();
            iconWrap.AddToClassList("build-catalog-card__icon-wrap");
            if (item.FacilityTexture != null)
            {
                iconWrap.style.backgroundImage = new StyleBackground(Background.FromTexture2D(item.FacilityTexture));
            }

            var info = new VisualElement();
            info.AddToClassList("build-catalog-card__info");

            var name = new Label(item.Name);
            name.AddToClassList("build-catalog-card__name");

            var costRow = new VisualElement();
            costRow.AddToClassList("build-catalog-card__cost-row");

            var coinBadge = new VisualElement();
            coinBadge.AddToClassList("build-catalog-card__coin-badge");

            var costLabel = new Label();
            costLabel.AddToClassList("build-catalog-card__cost-label");

            if (isStorage)
            {
                coinBadge.style.display = DisplayStyle.None;
                costLabel.text = $"×{item.Quantity}";
            }
            else
            {
                if (item.PriceIconTexture != null)
                {
                    coinBadge.style.backgroundImage = new StyleBackground(Background.FromTexture2D(item.PriceIconTexture));
                }
                costLabel.text = item.CostAmount.ToString();
            }

            costRow.Add(coinBadge);
            costRow.Add(costLabel);
            info.Add(name);
            info.Add(costRow);

            card.Add(iconWrap);
            card.Add(info);
            return card;
        }

        private void SetupDragScroll(ScrollView scrollView)
        {
            const float DragThreshold = 5f;
            bool tracking = false;
            bool dragging = false;
            float lastX = 0f;
            int trackedPointerId = -1;

            scrollView.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0)
                {
                    return;
                }
                // Touch uses native ScrollView scrolling (touch-scroll-type="Elastic" in UXML).
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch) return;
                tracking = true;
                dragging = false;
                lastX = e.position.x;
                trackedPointerId = e.pointerId;
                interaction?.SetPointerDownOnBuildCatalog(true);
            }, TrickleDown.TrickleDown);

            scrollView.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!tracking || e.pointerId != trackedPointerId)
                {
                    return;
                }
                float delta = lastX - e.position.x;
                if (!dragging)
                {
                    if (Mathf.Abs(delta) < DragThreshold)
                    {
                        return;
                    }
                    dragging = true;
                    scrollView.CapturePointer(e.pointerId);
                }
                lastX = e.position.x;
                scrollView.scrollOffset = new Vector2(scrollView.scrollOffset.x + delta, scrollView.scrollOffset.y);
            });

            scrollView.RegisterCallback<PointerUpEvent>(e =>
            {
                if (e.pointerId != trackedPointerId)
                {
                    return;
                }
                tracking = false;
                interaction?.SetPointerDownOnBuildCatalog(false);
                if (dragging)
                {
                    dragging = false;
                    if (scrollView.HasPointerCapture(e.pointerId))
                    {
                        scrollView.ReleasePointer(e.pointerId);
                    }
                }
            });

            scrollView.RegisterCallback<PointerCancelEvent>(e =>
            {
                tracking = false;
                dragging = false;
                interaction?.SetPointerDownOnBuildCatalog(false);
                if (scrollView.HasPointerCapture(e.pointerId))
                {
                    scrollView.ReleasePointer(e.pointerId);
                }
            });
        }

        private void OnStorageVersionChanged(int _)
        {
            if (selectedCategoryIndex == 0
                && buildCatalogList != null
                && viewModel.IsBuildCatalogOpen.Value)
            {
                RebuildItems(0);
            }
        }

        private void OnBuildCatalogOpenChanged(bool isOpen)
        {
            if (chatPanel != null)
            {
                chatPanel.EnableInClassList("hidden", isOpen);
            }

            if (buildCatalogPanel != null)
            {
                buildCatalogPanel.EnableInClassList("hidden", !isOpen);
            }

            // Default-selection only on transition false→true (per spec line 47).
            if (isOpen && !wasBuildCatalogOpen)
            {
                ApplyDefaultSelection();
            }
            wasBuildCatalogOpen = isOpen;

            RefreshNavigationButtonVisibility();
        }

        private async void OnFacilityCardClicked(CmsFacilityRow facility)
        {
            if (isBuying)
            {
                return;
            }

            if (!viewModel.HasEnoughMaterials(facility))
            {
                string message = LocalizationSettings.StringDatabase.GetLocalizedString("CommonUI", "Loc_NotEnoughItem");
                ToastMsg.Show(message);
                return;
            }

            isBuying = true;
            try
            {
                FacilityId? newId = await viewModel.BuyFacilityAsync(facility.No);

                // Unity null check: View may have been destroyed during the
                // await (scene unload, app shutdown). MainView is persistent so
                // this is rare, but cheap insurance.
                if (this == null || !isActiveAndEnabled)
                {
                    return;
                }
                if (!newId.HasValue || !newId.Value.IsValid)
                {
                    return;
                }
                // FacilityStore + ItemStore are already updated by the time the
                // UniTask resolves (publish is synchronous), so we can hand the new
                // id straight to the same placement entry point used by the
                // storage tab — no extra wait, no separate state lookup.
                FacilityClickHandler.NotifyInventoryPlacementRequested(newId.Value);
            }
            catch (Exception ex)
            {
                // async UniTaskVoid exceptions otherwise escape to the Unity
                // SynchronizationContext and can be lost on some platforms.
                Debug.LogException(ex);
            }
            finally
            {
                isBuying = false;
            }
        }

        private void OnOceanButtonClicked() => gameScene.LoadOcean();

        private void OnHomesteadButtonClicked() => gameScene.LoadHomestead();

        private void OnPortListButtonClicked()
        {
            // TODO: open port list popup
        }

        private void OnChatToggleClicked()
        {
            if (chatMsgsContainer == null || chatToggleButton == null)
            {
                return;
            }

            chatStage = chatStage switch
            {
                2 => 3,
                3 => 1,
                _ => 2,
            };
            ApplyChatStage();
        }

        private void ApplyChatStage()
        {
            if (chatMsgsContainer == null || chatToggleButton == null)
            {
                return;
            }

            switch (chatStage)
            {
                case 1:
                    chatMsgsContainer.RemoveFromClassList("hidden");
                    chatMsgsContainer.AddToClassList("main-hud__chat-msgs--expanded");
                    chatToggleButton.text = "▼";
                    break;
                case 3:
                    chatMsgsContainer.AddToClassList("hidden");
                    chatMsgsContainer.RemoveFromClassList("main-hud__chat-msgs--expanded");
                    chatToggleButton.text = "▲";
                    break;
                default:
                    chatMsgsContainer.RemoveFromClassList("hidden");
                    chatMsgsContainer.RemoveFromClassList("main-hud__chat-msgs--expanded");
                    chatToggleButton.text = "▼";
                    break;
            }
        }

        private void OnChatChannelButtonClicked()
        {
            if (chatChannelDropdown == null)
            {
                return;
            }
            chatChannelDropdown.ToggleInClassList("hidden");
        }

        private void OnExpandRowOpenChanged(bool isOpen)
        {
            if (expandRow != null)
            {
                expandRow.EnableInClassList("hidden", !isOpen);
            }
            if (unfoldLabel != null)
            {
                unfoldLabel.text = isOpen ? "닫기" : "더보기";
            }
            if (unfoldButton != null)
            {
                unfoldButton.EnableInClassList("main-hud__circle-btn--flipped", isOpen);
            }
        }

        private void WireChannelDropdown()
        {
            if (chatChannelDropdown == null)
            {
                return;
            }
            foreach (Button item in chatChannelDropdown.Query<Button>(className: "main-hud__chat-channel-item").ToList())
            {
                Button captured = item;
                captured.RegisterCallback<ClickEvent>(_ =>
                {
                    if (chatChannelLabel != null)
                    {
                        chatChannelLabel.text = $"항해 일지 — #{captured.text}";
                    }
                    chatChannelDropdown.AddToClassList("hidden");
                });
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            RefreshNavigationButtonVisibility();
        }

        private void RefreshNavigationButtonVisibility()
        {
            string sceneName = SceneManager.GetActiveScene().name;
            bool inHome = sceneName == "HomesteadScene";
            bool inOcean = sceneName == "OceanScene";
            bool catalogOpen = viewModel != null && viewModel.IsBuildCatalogOpen.Value;

            if (harvestAllCol != null)
            {
                harvestAllCol.EnableInClassList("hidden", !inHome || catalogOpen);
            }

            if (constructCol != null)
            {
                constructCol.EnableInClassList("hidden", !inHome || catalogOpen);
            }

            if (oceanCol != null)
            {
                oceanCol.EnableInClassList("hidden", !inHome || catalogOpen);
            }

            if (homesteadCol != null)
            {
                homesteadCol.EnableInClassList("hidden", !inOcean);
            }

            if (portListCol != null)
            {
                portListCol.EnableInClassList("hidden", !inOcean);
            }
        }

    }
}
