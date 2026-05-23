using UnityEngine.UIElements;
using FS1.Core.UI;
using FS1.ViewModels.Main;

namespace FS1.Views.Main.Sections
{
    public sealed class ChatSection : MainViewSection
    {
        private VisualElement chatPanel;
        private Button chatSendButton;

        private Button chatToggleButton;
        private Button chatChannelButton;
        private VisualElement chatChannelDropdown;
        private Label chatChannelLabel;
        private ScrollView chatMsgsContainer;
        private int chatStage = 2; // 2=normal(default) → 3=collapsed → 1=expanded → 2

        public ChatSection(VisualElement root, MainViewModel viewModel)
            : base(root, viewModel)
        {
        }

        public override void Setup()
        {
            QueryElements();
            BindEvents();
        }

        public override void Teardown()
        {
            UnbindEvents();
        }

        private void QueryElements()
        {
            chatPanel = root.Q<VisualElement>("main-hud__chat");
            chatSendButton = root.Q<Button>("main-hud__chat-send");

            chatToggleButton    = root.Q<Button>("main-hud__chat-toggle");
            chatChannelButton   = root.Q<Button>("main-hud__chat-channel-btn");
            chatChannelDropdown = root.Q<VisualElement>("main-hud__chat-channel-dropdown");
            chatChannelLabel    = root.Q<Label>("main-hud__chat-channel-label");
            chatMsgsContainer   = root.Q<ScrollView>("main-hud__chat-msgs");

            if (chatMsgsContainer != null)
            {
                ScrollViewDragScroll.Enable(chatMsgsContainer, ScrollAxis.Vertical);
            }

            WireChannelDropdown();
        }

        private void BindEvents()
        {
            if (chatSendButton != null) chatSendButton.clicked += viewModel.OnChatSendClicked;
            if (chatToggleButton != null) chatToggleButton.clicked += OnChatToggleClicked;
            if (chatChannelButton != null) chatChannelButton.clicked += OnChatChannelButtonClicked;
            viewModel.IsBottomTrayOpen.ValueChanged += OnBottomTrayOpenChanged;
        }

        private void UnbindEvents()
        {
            if (chatSendButton != null) chatSendButton.clicked -= viewModel.OnChatSendClicked;
            if (chatToggleButton != null) chatToggleButton.clicked -= OnChatToggleClicked;
            if (chatChannelButton != null) chatChannelButton.clicked -= OnChatChannelButtonClicked;
            viewModel.IsBottomTrayOpen.ValueChanged -= OnBottomTrayOpenChanged;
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

        private void OnBottomTrayOpenChanged(bool isOpen)
        {
            if (chatPanel != null)
            {
                chatPanel.EnableInClassList("hidden", isOpen);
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
    }
}
