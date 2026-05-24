using UnityEngine.UIElements;
using FS1.Core.UI;
using FS1.Factories;
using FS1.ViewModels.Chat;
using FS1.Views.Chat;
using FS1.ViewModels.Main;

namespace FS1.Views.Main.Sections
{
    /// <summary>
    /// Manages the collapsed chat bar in MainView (bottom-left). Shows a
    /// chat icon + the last received message. Clicking the bar opens the
    /// full ChatPopupView via the injected factory. The bar hides when the
    /// bottom tray is open or the chat popup is visible.
    /// </summary>
    public sealed class ChatSection : MainViewSection
    {
        private readonly PopupFactory<ChatPopupView> chatPopupFactory;
        private readonly ChatPopupViewModel chatViewModel;

        private const int MaxMessageLength = 20;

        private VisualElement chatBar;
        private StrokeFillLabel nickLabel;
        private StrokeFillLabel textLabel;

        public ChatSection(
            VisualElement root,
            MainViewModel viewModel,
            PopupFactory<ChatPopupView> chatPopupFactory,
            ChatPopupViewModel chatViewModel)
            : base(root, viewModel)
        {
            this.chatPopupFactory = chatPopupFactory;
            this.chatViewModel = chatViewModel;
        }

        public override void Setup()
        {
            QueryElements();
            SetTempData();
            BindEvents();
        }

        public override void Teardown()
        {
            UnbindEvents();
        }

        private void QueryElements()
        {
            chatBar = root.Q<VisualElement>("main-hud__chat-bar");
            nickLabel = root.Q<StrokeFillLabel>("main-hud__chat-bar-nick");
            textLabel = root.Q<StrokeFillLabel>("main-hud__chat-bar-text");
        }

        /// <summary>
        /// Populates the collapsed bar with the last message from the
        /// reference HTML (루카스's world chat message).
        /// </summary>
        private void SetTempData()
        {
            // TODO(localization): replace with real chat data when available
            if (nickLabel != null) nickLabel.text = ChatPopupViewModel.LastMsgNick;
            if (textLabel != null)
            {
                string msg = ChatPopupViewModel.LastMsgText;
                textLabel.text = msg.Length > MaxMessageLength
                    ? msg.Substring(0, MaxMessageLength) + "..."
                    : msg;
            }
        }

        private void BindEvents()
        {
            if (chatBar != null)
            {
                chatBar.RegisterCallback<ClickEvent>(OnChatBarClicked);
            }
            viewModel.IsBottomTrayOpen.ValueChanged += OnBottomTrayOpenChanged;
            chatViewModel.IsPopupOpen.ValueChanged += OnPopupOpenChanged;
        }

        private void UnbindEvents()
        {
            if (chatBar != null)
            {
                chatBar.UnregisterCallback<ClickEvent>(OnChatBarClicked);
            }
            viewModel.IsBottomTrayOpen.ValueChanged -= OnBottomTrayOpenChanged;
            chatViewModel.IsPopupOpen.ValueChanged -= OnPopupOpenChanged;
        }

        private void OnChatBarClicked(ClickEvent evt)
        {
            chatPopupFactory?.Open();
        }

        private void OnBottomTrayOpenChanged(bool isOpen)
        {
            UpdateBarVisibility();
        }

        private void OnPopupOpenChanged(bool isOpen)
        {
            UpdateBarVisibility();
        }

        /// <summary>
        /// Hides the collapsed bar when either the bottom tray or the
        /// chat popup is open. Shows it otherwise.
        /// </summary>
        private void UpdateBarVisibility()
        {
            bool shouldHide = viewModel.IsBottomTrayOpen.Value
                || chatViewModel.IsPopupOpen.Value;
            chatBar?.EnableInClassList("hidden", shouldHide);
        }
    }
}
