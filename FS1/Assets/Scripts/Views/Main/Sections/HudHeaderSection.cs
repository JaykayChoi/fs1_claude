using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using FS1.Core.UI;
using FS1.ViewModels.Main;

namespace FS1.Views.Main.Sections
{
    public sealed class HudHeaderSection : MainViewSection
    {
        private const string LocTable = "CommonUI";

        private Label avatarInitial;
        private StrokeFillLabel profileName;
        private VisualElement xpFill;

        private StrokeFillLabel questGoal;
        private StrokeFillLabel questSub;

        private Button unfoldButton;
        private Button eventButton;
        private Button mailButton;
        private Button invenButton;
        private Button extraMenuButton;

        private VisualElement expandRow;
        private StrokeFillLabel unfoldLabel;
        private StrokeFillLabel companionLabel;
        private StrokeFillLabel skillLabel;
        private StrokeFillLabel eventLabel;
        private StrokeFillLabel mailLabel;
        private StrokeFillLabel invenLabel;
        private StrokeFillLabel menuLabel;

        public HudHeaderSection(VisualElement root, MainViewModel viewModel)
            : base(root, viewModel)
        {
        }

        public override void Setup()
        {
            QueryElements();
            BindEvents();
            RefreshInitial();
            RefreshLabels();
        }

        public override void Teardown()
        {
            UnbindEvents();
        }

        public override void OnLocaleChanged()
        {
            RefreshLabels();
            OnExpandRowOpenChanged(viewModel.IsExpandRowOpen.Value);
        }

        private void QueryElements()
        {
            avatarInitial = root.Q<Label>("main-hud__avatar-initial");
            profileName = root.Q<StrokeFillLabel>("main-hud__profile-name");
            xpFill = root.Q<VisualElement>("main-hud__xp-fill");

            questGoal = root.Q<StrokeFillLabel>("main-hud__quest-goal");
            questSub = root.Q<StrokeFillLabel>("main-hud__quest-sub");

            unfoldButton = root.Q<Button>("main-hud__unfold-button");
            eventButton = root.Q<Button>("main-hud__event-button");
            mailButton = root.Q<Button>("main-hud__mail-button");
            invenButton = root.Q<Button>("main-hud__inven-button");
            extraMenuButton = root.Q<Button>("main-hud__extra-menu-button");

            expandRow = root.Q<VisualElement>("main-hud__expand-row");
            unfoldLabel = root.Q<StrokeFillLabel>("main-hud__unfold-label");
            companionLabel = root.Q<StrokeFillLabel>("main-hud__companion-label");
            skillLabel = root.Q<StrokeFillLabel>("main-hud__skill-label");
            eventLabel = root.Q<StrokeFillLabel>("main-hud__event-label");
            mailLabel = root.Q<StrokeFillLabel>("main-hud__mail-label");
            invenLabel = root.Q<StrokeFillLabel>("main-hud__inven-label");
            menuLabel = root.Q<StrokeFillLabel>("main-hud__menu-label");
        }

        private void BindEvents()
        {
            if (unfoldButton != null) unfoldButton.clicked += viewModel.OnUnfoldClicked;
            if (eventButton != null) eventButton.clicked += viewModel.OnEventClicked;
            if (mailButton != null) mailButton.clicked += viewModel.OnMailClicked;
            if (invenButton != null) invenButton.clicked += viewModel.OnInvenClicked;
            if (extraMenuButton != null) extraMenuButton.clicked += viewModel.ToggleMenu;

            viewModel.PlayerName.ValueChanged += OnPlayerNameChanged;
            viewModel.XpProgress.ValueChanged += OnXpProgressChanged;
            viewModel.QuestGoal.ValueChanged += OnQuestGoalChanged;
            viewModel.QuestSub.ValueChanged += OnQuestSubChanged;
            viewModel.IsExpandRowOpen.ValueChanged += OnExpandRowOpenChanged;
        }

        private void UnbindEvents()
        {
            if (unfoldButton != null) unfoldButton.clicked -= viewModel.OnUnfoldClicked;
            if (eventButton != null) eventButton.clicked -= viewModel.OnEventClicked;
            if (mailButton != null) mailButton.clicked -= viewModel.OnMailClicked;
            if (invenButton != null) invenButton.clicked -= viewModel.OnInvenClicked;
            if (extraMenuButton != null) extraMenuButton.clicked -= viewModel.ToggleMenu;

            viewModel.PlayerName.ValueChanged -= OnPlayerNameChanged;
            viewModel.XpProgress.ValueChanged -= OnXpProgressChanged;
            viewModel.QuestGoal.ValueChanged -= OnQuestGoalChanged;
            viewModel.QuestSub.ValueChanged -= OnQuestSubChanged;
            viewModel.IsExpandRowOpen.ValueChanged -= OnExpandRowOpenChanged;
        }

        private void RefreshInitial()
        {
            OnPlayerNameChanged(viewModel.PlayerName.Value);
            OnXpProgressChanged(viewModel.XpProgress.Value);
            OnQuestGoalChanged(viewModel.QuestGoal.Value);
            OnQuestSubChanged(viewModel.QuestSub.Value);
            OnExpandRowOpenChanged(viewModel.IsExpandRowOpen.Value);
        }

        private void RefreshLabels()
        {
            SetLabel(companionLabel, "Loc_Top_Companion");
            SetLabel(skillLabel, "Loc_Top_Skill");
            SetLabel(eventLabel, "Loc_Top_Event");
            SetLabel(mailLabel, "Loc_Top_Mail");
            SetLabel(invenLabel, "Loc_Top_Inven");
            SetLabel(menuLabel, "Loc_Top_Menu");
        }

        private static void SetLabel(StrokeFillLabel label, string key)
        {
            if (label == null) return;
            label.text = LocalizationSettings.StringDatabase.GetLocalizedString(LocTable, key);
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

        private void OnExpandRowOpenChanged(bool isOpen)
        {
            if (expandRow != null)
            {
                expandRow.EnableInClassList("hidden", !isOpen);
            }
            if (unfoldLabel != null)
            {
                string key = isOpen ? "Loc_Top_Close" : "Loc_Top_Unfold";
                unfoldLabel.text = LocalizationSettings.StringDatabase.GetLocalizedString(LocTable, key);
            }
            if (unfoldButton != null)
            {
                unfoldButton.EnableInClassList("main-hud__circle-btn--flipped", isOpen);
            }
        }
    }
}
