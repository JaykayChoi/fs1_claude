using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Localization;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.DI;
using FS1.Core.Navigation;
using FS1.Core.Popup;
using FS1.Core.Config;
using FS1.Game.Camera;
using FS1.Game.Player;
using FS1.Game.World;
using FS1.Models;
using FS1.ViewModels.Main;
using VContainer;

namespace FS1.Views.Main
{
    public sealed class MainView : HudViewBase
    {
        private static MainView instance;
        private bool isActiveInstance;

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
        private FacilityStore facilityStore;
        private bool wasBuildCatalogOpen;

        private FacilityStore Store
        {
            get
            {
                if (facilityStore == null)
                {
                    var scope = UnityEngine.Object.FindAnyObjectByType<ProjectLifetimeScope>();
                    facilityStore = scope?.Container.Resolve<FacilityStore>();
                }
                return facilityStore;
            }
        }

        [SerializeField]
        private PopupManager popupManager;

        [SerializeField]
        private HudManager hudManager;

        [SerializeField]
        private ProductionPopupView productionPopupViewPrefab;

        [SerializeField]
        private GameConfig gameConfig;

        [SerializeField]
        private PlayerController playerController;

        [SerializeField]
        private CameraFollow cameraFollow;

        private ProductionPopupView productionPopupViewInstance;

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
        private Button islandButton;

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

        private void Awake()
        {
            if (instance != null)
            {
                Destroy(gameObject);
                return;
            }
            base.Awake();
            instance = this;
            isActiveInstance = true;
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        protected override void OnLocaleChanged()
        {
            if (!isActiveInstance || buildCatalogCatList == null)
            {
                return;
            }
            PopulateBuildCatalog();
        }

        private void Start()
        {
            if (!isActiveInstance)
            {
                return;
            }
            viewModel = new MainViewModel();
            hudManager.SetRoot(this);
            FacilityClickHandler.FacilityClicked += OnFacilityClicked;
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
            if (instance == this)
            {
                instance = null;
                SceneManager.sceneLoaded -= OnSceneLoaded;
            }
            if (!isActiveInstance)
            {
                return;
            }
            FacilityClickHandler.FacilityClicked -= OnFacilityClicked;
            UnbindEvents();
            if (storageLabel != null)
            {
                storageLabel.StringChanged -= OnStorageLabelChanged;
            }
            viewModel?.Dispose();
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
                viewModel.IsBuildCatalogOpen.Value = s.IsBuildCatalogOpen;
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
            if (productionPopupViewInstance == null)
            {
                productionPopupViewInstance = Instantiate(productionPopupViewPrefab);
            }
            productionPopupViewInstance.OpenPopup(facilityId);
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
            islandButton = root.Q<Button>("main-hud__island-button");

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
            if (islandButton != null) islandButton.clicked += OnIslandButtonClicked;
            if (chatSendButton != null) chatSendButton.clicked += viewModel.OnChatSendClicked;
            if (buildCatalogBackButton != null) buildCatalogBackButton.clicked += viewModel.OnBuildCatalogBackClicked;

            viewModel.PlayerName.ValueChanged += OnPlayerNameChanged;
            viewModel.XpProgress.ValueChanged += OnXpProgressChanged;
            viewModel.QuestGoal.ValueChanged += OnQuestGoalChanged;
            viewModel.QuestSub.ValueChanged += OnQuestSubChanged;
            viewModel.IsBuildCatalogOpen.ValueChanged += OnBuildCatalogOpenChanged;
        }

        private void UnbindEvents()
        {
            if (unfoldButton != null) unfoldButton.clicked -= viewModel.OnUnfoldClicked;
            if (eventButton != null) eventButton.clicked -= viewModel.OnEventClicked;
            if (mailButton != null) mailButton.clicked -= viewModel.OnMailClicked;
            if (invenButton != null) invenButton.clicked -= viewModel.OnInvenClicked;
            if (extraMenuButton != null) extraMenuButton.clicked -= viewModel.ToggleMenu;
            if (constructButton != null) constructButton.clicked -= viewModel.OnConstructClicked;
            if (oceanButton != null) oceanButton.clicked -= OnOceanButtonClicked;
            if (islandButton != null) islandButton.clicked -= OnIslandButtonClicked;
            if (chatSendButton != null) chatSendButton.clicked -= viewModel.OnChatSendClicked;
            if (buildCatalogBackButton != null) buildCatalogBackButton.clicked -= viewModel.OnBuildCatalogBackClicked;

            if (viewModel != null)
            {
                viewModel.PlayerName.ValueChanged -= OnPlayerNameChanged;
                viewModel.XpProgress.ValueChanged -= OnXpProgressChanged;
                viewModel.QuestGoal.ValueChanged -= OnQuestGoalChanged;
                viewModel.QuestSub.ValueChanged -= OnQuestSubChanged;
                viewModel.IsBuildCatalogOpen.ValueChanged -= OnBuildCatalogOpenChanged;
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
            bool hasInventory = Store != null
                && Store.Facilities.Any(f => f.State == EFacilityState.Inventory);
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
                buildCatalogList.Add(CreateItemCard(BuildCatalogItem(facility), false));
            }
        }

        private void RebuildStorageItems()
        {
            if (Store == null)
            {
                return;
            }

            var grouped = Store.Facilities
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
                buildCatalogList.Add(CreateItemCard(item, true));
            }
        }

        private static CatalogItem BuildCatalogItem(CmsFacilityRow facility)
        {
            string name = facility.ItemNoRow?.Name ?? string.Empty;

            // TEMP: MaterialItemAmounts 배열의 첫 번째 원소를 가격으로 사용. 추후 다수 재료 지원 예정.
            bool hasMaterial = facility.MaterialItemNosRows != null && facility.MaterialItemNosRows.Count > 0;
            int costAmount = hasMaterial ? facility.MaterialItemAmounts[0] : 0;

            // TEMP: Facility CMS의 Sprite 필드를 아이콘으로 임시 사용. 추후 전용 UI 아이콘으로 교체 예정.
            Texture2D facilityTexture = !string.IsNullOrEmpty(facility.Sprite)
                ? Resources.Load<Texture2D>(FacilityTexturePath + facility.Sprite)
                : null;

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

        private static void SetupDragScroll(ScrollView scrollView)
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
                tracking = true;
                dragging = false;
                lastX = e.position.x;
                trackedPointerId = e.pointerId;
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
                if (scrollView.HasPointerCapture(e.pointerId))
                {
                    scrollView.ReleasePointer(e.pointerId);
                }
            });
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
            ApplyManualCatalogOverrides(isOpen);
        }

        private void OnOceanButtonClicked() => SceneManager.LoadScene("OceanScene");

        private void OnIslandButtonClicked() => SceneManager.LoadScene("IslandScene");

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            RefreshNavigationButtonVisibility();
        }

        private void RefreshNavigationButtonVisibility()
        {
            string sceneName = SceneManager.GetActiveScene().name;
            bool inHome = sceneName == "IslandScene";
            bool inOcean = sceneName == "OceanScene";
            bool catalogOpen = viewModel != null && viewModel.IsBuildCatalogOpen.Value;

            if (constructButton != null)
            {
                constructButton.EnableInClassList("hidden", !inHome || catalogOpen);
            }

            if (oceanButton != null)
            {
                oceanButton.EnableInClassList("hidden", !inHome || catalogOpen);
            }

            if (islandButton != null)
            {
                islandButton.EnableInClassList("hidden", !inOcean);
            }
        }

        private void ApplyManualCatalogOverrides(bool isOpen)
        {
            if (gameConfig == null
                || gameConfig.controlMode != ControlMode.Manual)
            {
                return;
            }

            if (playerController != null)
            {
                playerController.IsMovementBlocked = isOpen;
            }

            if (cameraFollow != null)
            {
                cameraFollow.ForceDragPan = isOpen;
            }
        }
    }
}
