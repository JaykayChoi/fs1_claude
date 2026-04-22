using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.Navigation;
using FS1.Core.Popup;
using FS1.Game.World;
using FS1.ViewModels.Main;

namespace FS1.Views.Main
{
    public sealed class MainView : HudViewBase
    {
        private struct CatalogCategory
        {
            public string Icon;
            public string Name;
        }

        private struct CatalogItem
        {
            public string Name;
            public int GoldCost;
            public int Count;
            public Color IconBgColor;
            public string IconText;
        }

        private static readonly CatalogCategory[] TempCategories =
        {
            new CatalogCategory { Icon = "*", Name = "빠른건설" },
            new CatalogCategory { Icon = "o", Name = "항구·물류" },
            new CatalogCategory { Icon = "T", Name = "자원채집" },
            new CatalogCategory { Icon = "=", Name = "저장소" },
            new CatalogCategory { Icon = "#", Name = "기초생산" },
            new CatalogCategory { Icon = "~", Name = "가공·제작" },
            new CatalogCategory { Icon = "!", Name = "동력" },
            new CatalogCategory { Icon = "+", Name = "편의시설" },
            new CatalogCategory { Icon = "x", Name = "방어" },
        };

        private static readonly Dictionary<int, CatalogItem[]> TempItems = new Dictionary<int, CatalogItem[]>
        {
            {
                0, new[]
                {
                    new CatalogItem { Name = "선원 오두막", GoldCost = 120, Count = 3, IconBgColor = new Color(0.65f, 0.25f, 0.15f), IconText = "H" },
                    new CatalogItem { Name = "사탕수수 농장", GoldCost = 80, Count = 5, IconBgColor = new Color(0.20f, 0.50f, 0.20f), IconText = "F" },
                    new CatalogItem { Name = "코코넛 숲", GoldCost = 95, Count = 2, IconBgColor = new Color(0.40f, 0.40f, 0.40f), IconText = "W" },
                    new CatalogItem { Name = "럼 증류소", GoldCost = 340, Count = 1, IconBgColor = new Color(0.15f, 0.50f, 0.60f), IconText = "D" },
                    new CatalogItem { Name = "작은 부두", GoldCost = 260, Count = 1, IconBgColor = new Color(0.15f, 0.35f, 0.65f), IconText = "P" },
                    new CatalogItem { Name = "어선 선착장", GoldCost = 150, Count = 4, IconBgColor = new Color(0.15f, 0.45f, 0.55f), IconText = "B" },
                }
            },
            {
                1, new[]
                {
                    new CatalogItem { Name = "목재 창고", GoldCost = 200, Count = 2, IconBgColor = new Color(0.50f, 0.35f, 0.15f), IconText = "S" },
                    new CatalogItem { Name = "항구 등대", GoldCost = 480, Count = 1, IconBgColor = new Color(0.20f, 0.40f, 0.70f), IconText = "L" },
                    new CatalogItem { Name = "화물 부두", GoldCost = 320, Count = 2, IconBgColor = new Color(0.25f, 0.45f, 0.60f), IconText = "C" },
                }
            },
            {
                2, new[]
                {
                    new CatalogItem { Name = "코코넛 농장", GoldCost = 110, Count = 4, IconBgColor = new Color(0.20f, 0.55f, 0.25f), IconText = "C" },
                    new CatalogItem { Name = "사탕수수밭", GoldCost = 75, Count = 6, IconBgColor = new Color(0.30f, 0.60f, 0.20f), IconText = "S" },
                    new CatalogItem { Name = "광산", GoldCost = 250, Count = 1, IconBgColor = new Color(0.45f, 0.40f, 0.35f), IconText = "M" },
                }
            },
        };

        private MainViewModel viewModel;

        [SerializeField]
        private PopupManager popupManager;

        [SerializeField]
        private HudManager hudManager;

        [SerializeField]
        private ManufactoryPopupView manufactoryPopupView;

        // Resource labels
        private Label goldLabel;
        private Label gemLabel;
        private Label laborLabel;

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

        // Construct button
        private Button constructButton;

        // Build catalog
        private VisualElement buildCatalogPanel;
        private Button buildCatalogBackButton;
        private VisualElement buildCatalogCatList;
        private VisualElement buildCatalogList;
        private int selectedCategoryIndex;

        private struct MainViewShortcut
        {
            public bool IsBuildCatalogOpen;
            public int SelectedCategoryIndex;
        }

        private void Start()
        {
            viewModel = new MainViewModel();
            hudManager.SetRoot(this);
            FacilityClickHandler.FacilityClicked += OnFacilityClicked;
            QueryElements();
            BindEvents();
            RefreshAll();
            PopulateBuildCatalog();
        }

        private void OnDestroy()
        {
            FacilityClickHandler.FacilityClicked -= OnFacilityClicked;
            UnbindEvents();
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
            if (manufactoryPopupView != null)
            {
                manufactoryPopupView.OpenPopup(facilityId);
            }
        }

        private void QueryElements()
        {
            goldLabel = root.Q<Label>("main-hud__gold-label");
            gemLabel = root.Q<Label>("main-hud__gem-label");
            laborLabel = root.Q<Label>("main-hud__labor-label");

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

            buildCatalogPanel = root.Q<VisualElement>("main-hud__build-catalog");
            buildCatalogBackButton = root.Q<Button>("main-hud__build-catalog-back");
            buildCatalogCatList = root.Q<VisualElement>("main-hud__build-catalog-cat-list");
            buildCatalogList = root.Q<VisualElement>("main-hud__build-catalog-list");
        }

        private void BindEvents()
        {
            if (unfoldButton != null) unfoldButton.clicked += viewModel.OnUnfoldClicked;
            if (eventButton != null) eventButton.clicked += viewModel.OnEventClicked;
            if (mailButton != null) mailButton.clicked += viewModel.OnMailClicked;
            if (invenButton != null) invenButton.clicked += viewModel.OnInvenClicked;
            if (extraMenuButton != null) extraMenuButton.clicked += viewModel.ToggleMenu;
            if (constructButton != null) constructButton.clicked += viewModel.OnConstructClicked;
            if (chatSendButton != null) chatSendButton.clicked += viewModel.OnChatSendClicked;
            if (buildCatalogBackButton != null) buildCatalogBackButton.clicked += viewModel.OnBuildCatalogBackClicked;

            viewModel.Gold.ValueChanged += OnGoldChanged;
            viewModel.GemCount.ValueChanged += OnGemChanged;
            viewModel.Labor.ValueChanged += OnLaborChanged;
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
            if (chatSendButton != null) chatSendButton.clicked -= viewModel.OnChatSendClicked;
            if (buildCatalogBackButton != null) buildCatalogBackButton.clicked -= viewModel.OnBuildCatalogBackClicked;

            viewModel.Gold.ValueChanged -= OnGoldChanged;
            viewModel.GemCount.ValueChanged -= OnGemChanged;
            viewModel.Labor.ValueChanged -= OnLaborChanged;
            viewModel.PlayerName.ValueChanged -= OnPlayerNameChanged;
            viewModel.XpProgress.ValueChanged -= OnXpProgressChanged;
            viewModel.QuestGoal.ValueChanged -= OnQuestGoalChanged;
            viewModel.QuestSub.ValueChanged -= OnQuestSubChanged;
            viewModel.IsBuildCatalogOpen.ValueChanged -= OnBuildCatalogOpenChanged;
        }

        private void RefreshAll()
        {
            OnGoldChanged(viewModel.Gold.Value);
            OnGemChanged(viewModel.GemCount.Value);
            OnLaborChanged(viewModel.Labor.Value);
            OnPlayerNameChanged(viewModel.PlayerName.Value);
            OnXpProgressChanged(viewModel.XpProgress.Value);
            OnQuestGoalChanged(viewModel.QuestGoal.Value);
            OnQuestSubChanged(viewModel.QuestSub.Value);
            OnBuildCatalogOpenChanged(viewModel.IsBuildCatalogOpen.Value);
        }

        private void OnGoldChanged(string value)
        {
            if (goldLabel != null) goldLabel.text = value;
        }

        private void OnGemChanged(string value)
        {
            if (gemLabel != null) gemLabel.text = value;
        }

        private void OnLaborChanged(string value)
        {
            if (laborLabel != null) laborLabel.text = value;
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

            buildCatalogCatList.Clear();
            selectedCategoryIndex = 0;

            for (int i = 0; i < TempCategories.Length; i++)
            {
                int index = i;
                Button tab = CreateCategoryTab(TempCategories[i], i == 0);
                tab.clicked += () => SelectCategory(index);
                buildCatalogCatList.Add(tab);
            }

            RebuildItems(selectedCategoryIndex);
        }

        private void SelectCategory(int index)
        {
            if (index == selectedCategoryIndex)
            {
                return;
            }

            VisualElement prevTab = buildCatalogCatList.ElementAt(selectedCategoryIndex);
            prevTab.RemoveFromClassList("build-catalog-tab--selected");

            selectedCategoryIndex = index;

            VisualElement nextTab = buildCatalogCatList.ElementAt(selectedCategoryIndex);
            nextTab.AddToClassList("build-catalog-tab--selected");

            RebuildItems(selectedCategoryIndex);
        }

        private void RebuildItems(int categoryIndex)
        {
            buildCatalogList.Clear();

            if (!TempItems.TryGetValue(categoryIndex, out CatalogItem[] items))
            {
                return;
            }

            foreach (CatalogItem item in items)
            {
                buildCatalogList.Add(CreateItemCard(item));
            }
        }

        private static Button CreateCategoryTab(CatalogCategory category, bool selected)
        {
            var tab = new Button();
            tab.AddToClassList("build-catalog-tab");
            if (selected)
            {
                tab.AddToClassList("build-catalog-tab--selected");
            }

            var icon = new Label(category.Icon);
            icon.AddToClassList("build-catalog-tab__icon");

            var label = new Label(category.Name);
            label.AddToClassList("build-catalog-tab__label");

            tab.Add(icon);
            tab.Add(label);
            return tab;
        }

        private static VisualElement CreateItemCard(CatalogItem item)
        {
            var card = new Button();
            card.AddToClassList("build-catalog-card");

            var iconWrap = new VisualElement();
            iconWrap.AddToClassList("build-catalog-card__icon-wrap");
            iconWrap.style.backgroundColor = item.IconBgColor;

            var iconEmoji = new Label(item.IconText);
            iconEmoji.AddToClassList("build-catalog-card__icon-emoji");
            iconWrap.Add(iconEmoji);

            if (item.Count > 0)
            {
                var badge = new VisualElement();
                badge.AddToClassList("build-catalog-card__badge");
                var badgeLabel = new Label(item.Count.ToString());
                badgeLabel.AddToClassList("build-catalog-card__badge-label");
                badge.Add(badgeLabel);
                iconWrap.Add(badge);
            }

            var info = new VisualElement();
            info.AddToClassList("build-catalog-card__info");

            var name = new Label(item.Name);
            name.AddToClassList("build-catalog-card__name");

            var costRow = new VisualElement();
            costRow.AddToClassList("build-catalog-card__cost-row");

            var coinBadge = new VisualElement();
            coinBadge.AddToClassList("build-catalog-card__coin-badge");
            var coinLabel = new Label("G");
            coinLabel.AddToClassList("build-catalog-card__coin-label");
            coinBadge.Add(coinLabel);

            var costLabel = new Label(item.GoldCost.ToString());
            costLabel.AddToClassList("build-catalog-card__cost-label");

            costRow.Add(coinBadge);
            costRow.Add(costLabel);
            info.Add(name);
            info.Add(costRow);

            card.Add(iconWrap);
            card.Add(info);
            return card;
        }

        private void OnBuildCatalogOpenChanged(bool isOpen)
        {
            if (chatPanel != null)
            {
                chatPanel.EnableInClassList("hidden", isOpen);
            }

            if (constructButton != null)
            {
                constructButton.EnableInClassList("hidden", isOpen);
            }

            if (buildCatalogPanel != null)
            {
                buildCatalogPanel.EnableInClassList("hidden", !isOpen);
            }
        }
    }
}
