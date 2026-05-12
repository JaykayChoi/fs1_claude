using UnityEngine;
using UnityEngine.UIElements;
using FS1.ViewModels.Main;

namespace FS1.Views.Main.Sections
{
    public sealed class HudHeaderSection : MainViewSection
    {
        private Label avatarInitial;
        private Label profileName;
        private VisualElement xpFill;

        private Label questGoal;
        private Label questSub;

        private Button unfoldButton;
        private Button eventButton;
        private Button mailButton;
        private Button invenButton;
        private Button extraMenuButton;

        private VisualElement expandRow;
        private Label unfoldLabel;

        public HudHeaderSection(VisualElement root, MainViewModel viewModel)
            : base(root, viewModel)
        {
        }

        public override void Setup()
        {
            QueryElements();
            BindEvents();
            RefreshInitial();
        }

        public override void Teardown()
        {
            UnbindEvents();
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

            expandRow = root.Q<VisualElement>("main-hud__expand-row");
            unfoldLabel = root.Q<Label>("main-hud__unfold-label");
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
                unfoldLabel.text = isOpen ? "닫기" : "더보기";
            }
            if (unfoldButton != null)
            {
                unfoldButton.EnableInClassList("main-hud__circle-btn--flipped", isOpen);
            }
        }
    }
}
