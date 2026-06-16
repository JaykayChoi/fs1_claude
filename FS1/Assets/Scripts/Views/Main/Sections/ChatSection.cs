using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.UI;
using FS1.Factories;
using FS1.Models.Application;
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
        private readonly IReadOnlyHudOverlayState overlayState;

        private const int MaxMessageLength = 20;

        private VisualElement chatBar;
        private StrokeFillLabel nickLabel;
        private StrokeFillLabel textLabel;

        public ChatSection(
            VisualElement root,
            MainViewModel viewModel,
            PopupFactory<ChatPopupView> chatPopupFactory,
            ChatPopupViewModel chatViewModel,
            IReadOnlyHudOverlayState overlayState)
            : base(root, viewModel)
        {
            this.chatPopupFactory = chatPopupFactory;
            this.chatViewModel = chatViewModel;
            this.overlayState = overlayState;
        }

        public override void Setup()
        {
            QueryElements();
            SetTempData();
            BindEvents();
            // Prime: ChatSection now owns the chat-bar hidden class (HudChromeView no longer
            // writes it), so apply the full predicate once on setup.
            UpdateBarVisibility();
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
            // ChatSection is the SINGLE writer of the chat bar's hidden class. It folds the chrome
            // flag (formerly written by HudChromeView's regions table) with tray/popup + unlock,
            // so no two owners ever fight over this element. Subscribe the chrome flag + unlock.
            overlayState.CurrentChrome.ValueChanged += OnChromeChanged;
            viewModel.UnlockChanged += UpdateBarVisibility;
        }

        private void UnbindEvents()
        {
            if (chatBar != null)
            {
                chatBar.UnregisterCallback<ClickEvent>(OnChatBarClicked);
            }
            viewModel.IsBottomTrayOpen.ValueChanged -= OnBottomTrayOpenChanged;
            chatViewModel.IsPopupOpen.ValueChanged -= OnPopupOpenChanged;
            overlayState.CurrentChrome.ValueChanged -= OnChromeChanged;
            viewModel.UnlockChanged -= UpdateBarVisibility;
        }

        private void OnChatBarClicked(ClickEvent evt)
        {
            // Unlock gate: a locked-but-visible chat bar suppresses opening chat and toasts
            // "아직 사용할 수 없는 기능입니다." instead. Open is still the null-conditional call.
            viewModel.TryActivate(UnlockNoChat.Value, () => chatPopupFactory?.Open());
        }

        private void OnBottomTrayOpenChanged(bool isOpen)
        {
            UpdateBarVisibility();
        }

        private void OnPopupOpenChanged(bool isOpen)
        {
            UpdateBarVisibility();
        }

        private void OnChromeChanged(HudChromeSet chrome)
        {
            UpdateBarVisibility();
        }

        /// <summary>
        /// Single owner of the chat-bar hidden class. Hidden when the active HUD does not include
        /// the Chat chrome region (HudChromeSet.Chat — also off in the Steam build), the bottom
        /// tray or chat popup is open, OR the Chat unlock is locked-and-not-visible.
        /// </summary>
        private void UpdateBarVisibility()
        {
            bool chromeChatVisible = (overlayState.CurrentChrome.Value & HudChromeSet.Chat) != 0;
            bool shouldHide = !chromeChatVisible
                || viewModel.IsBottomTrayOpen.Value
                || chatViewModel.IsPopupOpen.Value
                || !viewModel.IsUnlockVisible(UnlockNoChat.Value);
            chatBar?.EnableInClassList("hidden", shouldHide);
        }
    }
}
