using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using FS1.ViewModels.Main;

namespace FS1.Views.Main
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class MainView : MonoBehaviour
    {
        private MainViewModel viewModel;
        private VisualElement root;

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
        private Button chatSendButton;

        // Construct button
        private Button constructButton;

        private void Start()
        {
            viewModel = new MainViewModel();
            root = GetComponent<UIDocument>().rootVisualElement;
            QueryElements();
            BindEvents();
            RefreshAll();
        }

        private void OnDestroy()
        {
            UnbindEvents();
            viewModel?.Dispose();
        }

        private void Update()
        {
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                viewModel.ToggleMenu();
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

            chatSendButton = root.Q<Button>("main-hud__chat-send");
            constructButton = root.Q<Button>("main-hud__construct-button");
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

            viewModel.Gold.ValueChanged += OnGoldChanged;
            viewModel.GemCount.ValueChanged += OnGemChanged;
            viewModel.Labor.ValueChanged += OnLaborChanged;
            viewModel.PlayerName.ValueChanged += OnPlayerNameChanged;
            viewModel.XpProgress.ValueChanged += OnXpProgressChanged;
            viewModel.QuestGoal.ValueChanged += OnQuestGoalChanged;
            viewModel.QuestSub.ValueChanged += OnQuestSubChanged;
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

            viewModel.Gold.ValueChanged -= OnGoldChanged;
            viewModel.GemCount.ValueChanged -= OnGemChanged;
            viewModel.Labor.ValueChanged -= OnLaborChanged;
            viewModel.PlayerName.ValueChanged -= OnPlayerNameChanged;
            viewModel.XpProgress.ValueChanged -= OnXpProgressChanged;
            viewModel.QuestGoal.ValueChanged -= OnQuestGoalChanged;
            viewModel.QuestSub.ValueChanged -= OnQuestSubChanged;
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
    }
}
