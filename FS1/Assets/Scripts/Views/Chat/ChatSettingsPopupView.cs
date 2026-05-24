using UnityEngine;
using UnityEngine.UIElements;
using FS1.Core.Popup;
using FS1.ViewModels.Chat;

namespace FS1.Views.Chat
{
    /// <summary>
    /// Standard centered PopupViewBase for chat settings. Stacks on top
    /// of ChatPopupView in PopupManager so ESC closes this first.
    /// All toggle rows are visual-only for the temp data phase.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class ChatSettingsPopupView : PopupViewBase
    {
        private Label heading;
        private Label group1Label;
        private Label group2Label;
        private Button confirmBtn;

        private Label toggleWorldLabel;
        private Label toggleSystemLabel;
        private Label toggleWhisperLabel;
        private Label toggleGuildLabel;
        private Label toggleSoundLabel;
        private Label toggleNotifyLabel;
        private Label toggleFilterLabel;

        private bool elementsQueried;

        protected override void OnPopupOpened()
        {
            if (!elementsQueried)
            {
                QueryElements();
                CreateToggleKnobs();
                elementsQueried = true;
            }

            PopulateLabels();
            BindEvents();
        }

        protected override void OnPopupClosed()
        {
            UnbindEvents();
        }

        private void QueryElements()
        {
            heading = root.Q<Label>("chat-settings__heading");
            group1Label = root.Q<Label>("chat-settings__group1-label");
            group2Label = root.Q<Label>("chat-settings__group2-label");
            confirmBtn = root.Q<Button>("chat-settings__confirm-btn");

            toggleWorldLabel = root.Q<Label>("chat-settings__toggle-world-label");
            toggleSystemLabel = root.Q<Label>("chat-settings__toggle-system-label");
            toggleWhisperLabel = root.Q<Label>("chat-settings__toggle-whisper-label");
            toggleGuildLabel = root.Q<Label>("chat-settings__toggle-guild-label");
            toggleSoundLabel = root.Q<Label>("chat-settings__toggle-sound-label");
            toggleNotifyLabel = root.Q<Label>("chat-settings__toggle-notify-label");
            toggleFilterLabel = root.Q<Label>("chat-settings__toggle-filter-label");
        }

        /// <summary>
        /// USS cannot use ::after pseudo-elements, so we create the toggle
        /// knob as a real child VisualElement for each toggle container.
        /// </summary>
        private void CreateToggleKnobs()
        {
            foreach (VisualElement toggle in root.Query<VisualElement>(className: "chat-settings__toggle").ToList())
            {
                if (toggle.childCount > 0)
                {
                    continue;
                }

                var knob = new VisualElement();
                knob.AddToClassList("chat-settings__toggle-knob");
                toggle.Add(knob);
            }
        }

        private void PopulateLabels()
        {
            // TODO(localization): replace with LocalizedString when available
            if (heading != null) heading.text = ChatPopupViewModel.SettingsHeading;
            if (group1Label != null) group1Label.text = ChatPopupViewModel.SettingsGroup1Label;
            if (group2Label != null) group2Label.text = ChatPopupViewModel.SettingsGroup2Label;
            if (confirmBtn != null) confirmBtn.text = ChatPopupViewModel.SettingsConfirmLabel;

            if (toggleWorldLabel != null) toggleWorldLabel.text = ChatPopupViewModel.ToggleWorldChat;
            if (toggleSystemLabel != null) toggleSystemLabel.text = ChatPopupViewModel.ToggleSystemAlert;
            if (toggleWhisperLabel != null) toggleWhisperLabel.text = ChatPopupViewModel.ToggleWhisperReceive;
            if (toggleGuildLabel != null) toggleGuildLabel.text = ChatPopupViewModel.ToggleGuildChat;
            if (toggleSoundLabel != null) toggleSoundLabel.text = ChatPopupViewModel.ToggleNewMsgSound;
            if (toggleNotifyLabel != null) toggleNotifyLabel.text = ChatPopupViewModel.ToggleLoginNotify;
            if (toggleFilterLabel != null) toggleFilterLabel.text = ChatPopupViewModel.ToggleProfanityFilter;
        }

        private void BindEvents()
        {
            if (confirmBtn != null)
            {
                confirmBtn.clicked += RequestClose;
            }

            foreach (VisualElement toggle in root.Query<VisualElement>(className: "chat-settings__toggle").ToList())
            {
                toggle.RegisterCallback<ClickEvent>(OnToggleClicked);
            }
        }

        private void UnbindEvents()
        {
            if (confirmBtn != null)
            {
                confirmBtn.clicked -= RequestClose;
            }

            foreach (VisualElement toggle in root.Query<VisualElement>(className: "chat-settings__toggle").ToList())
            {
                toggle.UnregisterCallback<ClickEvent>(OnToggleClicked);
            }
        }


        /// <summary>
        /// Visual-only toggle: flips the --on class. No actual
        /// functionality in the temp data phase.
        /// </summary>
        private static void OnToggleClicked(ClickEvent evt)
        {
            if (evt.currentTarget is VisualElement toggle)
            {
                toggle.ToggleInClassList("chat-settings__toggle--on");
                evt.StopPropagation();
            }
        }
    }
}
