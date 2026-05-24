using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using FS1.Core.Popup;
using FS1.Core.UI;
using FS1.Factories;
using FS1.ViewModels.Chat;
using VContainer;

namespace FS1.Views.Chat
{
    /// <summary>
    /// Left-anchored chat popup inheriting PopupViewBase. The backdrop
    /// uses picking-mode Ignore so world clicks pass through (non-modal).
    /// Chat closes only via the X button or ESC (PopupManager).
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class ChatPopupView : PopupViewBase
    {
        private ChatPopupViewModel viewModel;
        private PopupFactory<ChatSettingsPopupView> settingsFactory;

        // Sidebar elements
        private Label brandLabel;
        private VisualElement channelWorld;
        private VisualElement channelSystem;
        private VisualElement channelWhisper;
        private Label channelWorldLabel;
        private Label channelSystemLabel;
        private Label channelWhisperLabel;
        private Label channelWhisperBadge;
        private VisualElement whisperSubs;
        private VisualElement settingsBtn;
        private Label settingsLabel;

        // Main column elements
        private Label titleLabel;
        private Button closeBtn;
        private ScrollView messagesWorld;
        private ScrollView messagesSystem;
        private ScrollView partnerList;
        private VisualElement inputRow;
        private VisualElement addHint;
        private Label addHintText;
        private TextField chatInput;
        private Button sendBtn;
        private Label sendLabel;

        // Dynamic whisper 1:1 panels, keyed by partner key
        private readonly Dictionary<string, ScrollView> whisperPanels = new();

        // Tracks which sidebar sub-items exist
        private readonly Dictionary<string, VisualElement> whisperSubItems = new();

        private const string LocTable = "CommonUI";

        private bool elementsQueried;

        [Inject]
        public void Construct(
            ChatPopupViewModel viewModel,
            PopupFactory<ChatSettingsPopupView> settingsFactory)
        {
            this.viewModel = viewModel;
            this.settingsFactory = settingsFactory;
        }

        protected override void OnPopupOpened()
        {

            if (!elementsQueried)
            {
                QueryElements();
                PopulateStaticData();
                EnableDragScroll();
                elementsQueried = true;
            }

            PopulateLabels();
            BindEvents();

            viewModel.IsPopupOpen.Value = true;

            // Reset channel to world on every open
            viewModel.SwitchChannel("world");
            ApplyChannelState("world");

            // Reset scroll position for the visible panel
            if (messagesWorld != null)
            {
                messagesWorld.scrollOffset = Vector2.zero;
            }

            // Slide-in: defer the open class by one frame so the USS
            // transition plays (display:Flex must compute layout first)
            panel.schedule.Execute(() =>
                panel.AddToClassList("chat-popup__panel--open"))
                .StartingIn(1);
        }

        protected override void OnPopupClosed()
        {
            UnbindEvents();

            viewModel.IsPopupOpen.Value = false;
            panel.RemoveFromClassList("chat-popup__panel--open");
        }

        // ── Element queries ──

        private void QueryElements()
        {
            // Sidebar
            brandLabel = root.Q<Label>("chat-popup__sidebar-brand");
            channelWorld = root.Q<VisualElement>("chat-popup__channel-world");
            channelSystem = root.Q<VisualElement>("chat-popup__channel-system");
            channelWhisper = root.Q<VisualElement>("chat-popup__channel-whisper");
            channelWorldLabel = root.Q<Label>("chat-popup__channel-world-label");
            channelSystemLabel = root.Q<Label>("chat-popup__channel-system-label");
            channelWhisperLabel = root.Q<Label>("chat-popup__channel-whisper-label");
            channelWhisperBadge = root.Q<Label>("chat-popup__channel-whisper-badge");
            whisperSubs = root.Q<VisualElement>("chat-popup__whisper-subs");
            settingsBtn = root.Q<VisualElement>("chat-popup__settings-btn");
            settingsLabel = root.Q<Label>("chat-popup__settings-label");

            // Main column
            titleLabel = root.Q<Label>("chat-popup__title");
            closeBtn = root.Q<Button>("chat-popup__close-btn");
            messagesWorld = root.Q<ScrollView>("chat-popup__messages-world");
            messagesSystem = root.Q<ScrollView>("chat-popup__messages-system");
            partnerList = root.Q<ScrollView>("chat-popup__partner-list");
            inputRow = root.Q<VisualElement>("chat-popup__input-row");
            addHint = root.Q<VisualElement>("chat-popup__add-hint");
            addHintText = root.Q<Label>("chat-popup__add-hint-text");
            chatInput = root.Q<TextField>("chat-popup__input");
            sendBtn = root.Q<Button>("chat-popup__send-btn");
            sendLabel = root.Q<Label>("chat-popup__send-label");
        }

        // ── Static data population (once) ──

        private void PopulateStaticData()
        {
            PopulateMessages(messagesWorld, viewModel.WorldMessages, false);
            PopulateMessages(messagesSystem, viewModel.SystemMessages, true);
            PopulatePartnerList();
        }

        private void PopulateMessages(ScrollView container, List<ChatMessage> messages, bool isSystem)
        {
            if (container == null)
            {
                return;
            }

            foreach (ChatMessage msg in messages)
            {
                VisualElement row = CreateMessageElement(msg, isSystem);
                container.Add(row);
            }
        }

        private static VisualElement CreateMessageElement(ChatMessage msg, bool isSystem)
        {
            var row = new VisualElement();
            row.AddToClassList("chat-popup__msg");
            if (isSystem) row.AddToClassList("chat-popup__msg--system");

            // Avatar — plain colored circle (border-color identifies the speaker)
            var avatar = new VisualElement();
            avatar.AddToClassList("chat-popup__msg-avatar");
            avatar.AddToClassList("chat-popup__msg-avatar--" + msg.AvatarStyle);
            row.Add(avatar);

            // Body
            var body = new VisualElement();
            body.AddToClassList("chat-popup__msg-body");

            // Head: nick + tier + time
            var head = new VisualElement();
            head.AddToClassList("chat-popup__msg-head");

            var nick = new Label(msg.Nick);
            nick.AddToClassList("chat-popup__msg-nick");
            // "나" (self) uses teal; all others use gold
            if (msg.Nick == "나")
            {
                nick.AddToClassList("chat-popup__msg-nick--self");
            }
            nick.pickingMode = PickingMode.Ignore;
            head.Add(nick);

            if (!string.IsNullOrEmpty(msg.Tier))
            {
                var tier = new Label(msg.Tier);
                tier.AddToClassList("chat-popup__msg-tier");
                if (msg.IsVip) tier.AddToClassList("chat-popup__msg-tier--vip");
                tier.pickingMode = PickingMode.Ignore;
                head.Add(tier);
            }

            var time = new Label(msg.Time);
            time.AddToClassList("chat-popup__msg-time");
            time.pickingMode = PickingMode.Ignore;
            head.Add(time);

            body.Add(head);

            // Message text
            var text = new Label(msg.Text);
            text.AddToClassList("chat-popup__msg-text");
            text.pickingMode = PickingMode.Ignore;
            body.Add(text);

            row.Add(body);
            return row;
        }

        private void PopulatePartnerList()
        {
            if (partnerList == null)
            {
                return;
            }

            // Section label
            var label = new Label(L("Loc_Chat_PartnerListLabel"));
            label.AddToClassList("chat-popup__partner-list-label");
            label.pickingMode = PickingMode.Ignore;
            partnerList.Add(label);

            foreach (WhisperPartner partner in viewModel.WhisperPartners)
            {
                VisualElement row = CreatePartnerRow(partner);
                partnerList.Add(row);
            }
        }

        private VisualElement CreatePartnerRow(WhisperPartner partner)
        {
            var row = new VisualElement();
            row.AddToClassList("chat-popup__partner-row");

            // Avatar — plain colored circle (border-color identifies the partner)
            var avatar = new VisualElement();
            avatar.AddToClassList("chat-popup__partner-avatar");
            row.Add(avatar);

            // Info
            var info = new VisualElement();
            info.AddToClassList("chat-popup__partner-info");

            var head = new VisualElement();
            head.AddToClassList("chat-popup__partner-head");
            var name = new Label(partner.Name);
            name.AddToClassList("chat-popup__partner-name");
            name.pickingMode = PickingMode.Ignore;
            head.Add(name);
            var time = new Label(partner.LastTime);
            time.AddToClassList("chat-popup__partner-time");
            time.pickingMode = PickingMode.Ignore;
            head.Add(time);
            info.Add(head);

            var preview = new Label(partner.LastMessage);
            preview.AddToClassList("chat-popup__partner-preview");
            preview.pickingMode = PickingMode.Ignore;
            info.Add(preview);
            row.Add(info);

            // Meta
            var meta = new VisualElement();
            meta.AddToClassList("chat-popup__partner-meta");
            if (partner.UnreadCount > 0)
            {
                var unread = new Label(partner.UnreadCount.ToString());
                unread.AddToClassList("chat-popup__partner-unread");
                unread.pickingMode = PickingMode.Ignore;
                meta.Add(unread);
            }
            var chevron = new Label("›");
            chevron.AddToClassList("chat-popup__partner-chevron");
            chevron.pickingMode = PickingMode.Ignore;
            meta.Add(chevron);
            row.Add(meta);

            // Click opens the whisper conversation
            string key = partner.Key;
            row.RegisterCallback<ClickEvent>(_ => OnPartnerClicked(key));

            return row;
        }

        // ── Labels (refreshed on open and locale change) ──

        /// <summary>
        /// One-shot localization lookup from the CommonUI string table.
        /// Falls back to the key itself if the table or entry is missing.
        /// </summary>
        private static string L(string key)
        {
            return LocalizationSettings.StringDatabase.GetLocalizedString(LocTable, key);
        }

        private void PopulateLabels()
        {
            if (brandLabel != null) brandLabel.text = ChatPopupViewModel.BrandLabel;
            if (channelWorldLabel != null) channelWorldLabel.text = L("Loc_Chat_World");
            if (channelSystemLabel != null) channelSystemLabel.text = L("Loc_Chat_System");
            if (channelWhisperLabel != null) channelWhisperLabel.text = L("Loc_Chat_Whisper");
            if (settingsLabel != null) settingsLabel.text = L("Loc_Chat_Settings");
            if (addHintText != null) addHintText.text = ChatPopupViewModel.AddPartnerHint;
            if (chatInput != null) chatInput.textEdition.placeholder = L("Loc_Chat_InputPlaceholder");

            // Badge counts (temp data — only whisper badge remains in UXML)
            if (channelWhisperBadge != null) channelWhisperBadge.text = "7";
        }

        // ── Event binding (symmetric subscribe / unsubscribe) ──

        private void BindEvents()
        {
            if (channelWorld != null) channelWorld.RegisterCallback<ClickEvent>(OnWorldClicked);
            if (channelSystem != null) channelSystem.RegisterCallback<ClickEvent>(OnSystemClicked);
            if (channelWhisper != null) channelWhisper.RegisterCallback<ClickEvent>(OnWhisperClicked);
            if (closeBtn != null) closeBtn.clicked += RequestClose;
            if (settingsBtn != null) settingsBtn.RegisterCallback<ClickEvent>(OnSettingsClicked);
            if (sendBtn != null) sendBtn.clicked += OnSendClicked;
            if (chatInput != null)
            {
                chatInput.RegisterCallback<KeyDownEvent>(OnInputKeyDown);
                chatInput.RegisterCallback<FocusInEvent>(OnInputFocusIn);
                chatInput.RegisterCallback<FocusOutEvent>(OnInputFocusOut);
            }
        }

        private void UnbindEvents()
        {
            if (channelWorld != null) channelWorld.UnregisterCallback<ClickEvent>(OnWorldClicked);
            if (channelSystem != null) channelSystem.UnregisterCallback<ClickEvent>(OnSystemClicked);
            if (channelWhisper != null) channelWhisper.UnregisterCallback<ClickEvent>(OnWhisperClicked);
            if (closeBtn != null) closeBtn.clicked -= RequestClose;
            if (settingsBtn != null) settingsBtn.UnregisterCallback<ClickEvent>(OnSettingsClicked);
            if (sendBtn != null) sendBtn.clicked -= OnSendClicked;
            if (chatInput != null)
            {
                chatInput.UnregisterCallback<KeyDownEvent>(OnInputKeyDown);
                chatInput.UnregisterCallback<FocusInEvent>(OnInputFocusIn);
                chatInput.UnregisterCallback<FocusOutEvent>(OnInputFocusOut);
            }
        }

        // ── Channel switching ──

        private void OnChannelClicked(string channel)
        {
            viewModel.SwitchChannel(channel);
            ApplyChannelState(channel);
        }

        private void OnWorldClicked(ClickEvent evt) => OnChannelClicked("world");
        private void OnSystemClicked(ClickEvent evt) => OnChannelClicked("system");
        private void OnWhisperClicked(ClickEvent evt) => OnChannelClicked("whisper");

        private void ApplyChannelState(string channel)
        {
            // Hide input row for system channel (read-only)
            if (inputRow != null)
            {
                inputRow.style.display = (channel == "system")
                    ? DisplayStyle.None
                    : DisplayStyle.Flex;
            }

            // Sidebar active highlight
            channelWorld?.EnableInClassList("chat-popup__channel-item--active", channel == "world");
            channelSystem?.EnableInClassList("chat-popup__channel-item--active", channel == "system");
            channelWhisper?.EnableInClassList("chat-popup__channel-item--active",
                channel == "whisper" || viewModel.ActiveWhisperPartner.Value != null);

            // Show/hide content panels
            SetPanelVisible(messagesWorld, channel == "world");
            SetPanelVisible(messagesSystem, channel == "system");
            SetPanelVisible(partnerList,
                channel == "whisper" && viewModel.ActiveWhisperPartner.Value == null);

            // Hide all whisper 1:1 panels
            foreach (ScrollView whisperPanel in whisperPanels.Values)
            {
                SetPanelVisible(whisperPanel, false);
            }

            // Show active whisper partner's 1:1 panel if any
            string activePartner = viewModel.ActiveWhisperPartner.Value;
            if (activePartner != null && whisperPanels.TryGetValue(activePartner, out ScrollView activePanel))
            {
                SetPanelVisible(activePanel, true);
            }

            // Title
            if (titleLabel != null)
            {
                if (activePartner != null)
                {
                    WhisperPartner p = viewModel.WhisperPartners.Find(wp => wp.Key == activePartner);
                    titleLabel.text = p?.Name ?? activePartner;
                }
                else
                {
                    titleLabel.text = channel switch
                    {
                        "world" => L("Loc_Chat_World"),
                        "system" => L("Loc_Chat_System"),
                        "whisper" => L("Loc_Chat_Whisper"),
                        _ => "",
                    };
                }
            }

            // Input row mode
            bool isAddMode = viewModel.IsAddMode;
            inputRow?.EnableInClassList("chat-popup__input-row--add-mode", isAddMode);
            addHint?.EnableInClassList("hidden", !isAddMode);
            if (sendLabel != null)
            {
                sendLabel.text = isAddMode
                    ? L("Loc_Chat_Add")
                    : L("Loc_Chat_Send");
            }
            if (chatInput != null)
            {
                chatInput.value = "";
                chatInput.textEdition.placeholder = isAddMode
                    ? L("Loc_Chat_AddPartnerPlaceholder")
                    : L("Loc_Chat_InputPlaceholder");
            }

            // Whisper subs visibility
            whisperSubs?.EnableInClassList("hidden", viewModel.OpenPartners.Count == 0);
        }

        /// <summary>
        /// Shows or hides a panel, resetting scrollOffset when making visible
        /// (hidden ScrollViews can't reset properly — see UI_TOOLKIT.md §3).
        /// </summary>
        private static void SetPanelVisible(VisualElement panel, bool visible)
        {
            if (panel == null)
            {
                return;
            }

            panel.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (visible && panel is ScrollView sv)
            {
                sv.scrollOffset = Vector2.zero;
            }
        }

        // ── Whisper system ──

        private void OnPartnerClicked(string partnerKey)
        {
            viewModel.OpenWhisper(partnerKey);
            EnsureWhisperPanel(partnerKey);
            EnsureWhisperSubItem(partnerKey);
            ApplyChannelState("whisper");
        }

        private void EnsureWhisperPanel(string partnerKey)
        {
            if (whisperPanels.ContainsKey(partnerKey))
            {
                return;
            }

            var sv = new ScrollView();
            sv.AddToClassList("chat-popup__messages");
            sv.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            sv.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            sv.touchScrollBehavior = ScrollView.TouchScrollBehavior.Elastic;
            sv.style.display = DisplayStyle.None;
            ScrollViewDragScroll.Enable(sv, ScrollAxis.Vertical);

            // Populate with conversation data
            if (viewModel.WhisperConversations.TryGetValue(partnerKey, out List<ChatMessage> msgs))
            {
                foreach (ChatMessage msg in msgs)
                {
                    VisualElement row = CreateMessageElement(msg, false);
                    row.AddToClassList("chat-popup__msg--whisper");
                    sv.Add(row);
                }
            }

            // Insert before the input row
            VisualElement main = root.Q<VisualElement>("chat-popup__main");
            if (main != null && inputRow != null)
            {
                int inputIndex = main.IndexOf(inputRow);
                main.Insert(inputIndex, sv);
            }

            whisperPanels[partnerKey] = sv;
        }

        private void EnsureWhisperSubItem(string partnerKey)
        {
            if (whisperSubItems.ContainsKey(partnerKey))
            {
                // Highlight this one, un-highlight others
                foreach (KeyValuePair<string, VisualElement> kvp in whisperSubItems)
                {
                    kvp.Value.EnableInClassList("chat-popup__whisper-sub-item--active",
                        kvp.Key == partnerKey);
                }
                return;
            }

            WhisperPartner partner = viewModel.WhisperPartners.Find(p => p.Key == partnerKey);
            if (partner == null || whisperSubs == null)
            {
                return;
            }

            var item = new VisualElement();
            item.AddToClassList("chat-popup__whisper-sub-item");
            item.AddToClassList("chat-popup__whisper-sub-item--active");

            var avatar = new VisualElement();
            avatar.AddToClassList("chat-popup__whisper-sub-avatar");
            item.Add(avatar);

            var nameLabel = new Label(partner.Name);
            nameLabel.enableRichText = false;
            nameLabel.AddToClassList("chat-popup__whisper-sub-name");
            nameLabel.pickingMode = PickingMode.Ignore;
            item.Add(nameLabel);

            var closeLabel = new Label("✕");
            closeLabel.AddToClassList("chat-popup__whisper-sub-close");
            string capturedKey = partnerKey;
            closeLabel.RegisterCallback<ClickEvent>(evt =>
            {
                evt.StopPropagation();
                OnWhisperSubClosed(capturedKey);
            });
            item.Add(closeLabel);

            // Click activates this whisper conversation
            item.RegisterCallback<ClickEvent>(_ => OnPartnerClicked(capturedKey));

            whisperSubs.Add(item);
            whisperSubItems[partnerKey] = item;
            whisperSubs.EnableInClassList("hidden", false);

            // Un-highlight other sub-items
            foreach (KeyValuePair<string, VisualElement> kvp in whisperSubItems)
            {
                kvp.Value.EnableInClassList("chat-popup__whisper-sub-item--active",
                    kvp.Key == partnerKey);
            }
        }

        private void OnWhisperSubClosed(string partnerKey)
        {
            viewModel.CloseWhisper(partnerKey);

            if (whisperSubItems.TryGetValue(partnerKey, out VisualElement subItem))
            {
                subItem.RemoveFromHierarchy();
                whisperSubItems.Remove(partnerKey);
            }

            whisperSubs?.EnableInClassList("hidden", viewModel.OpenPartners.Count == 0);

            // If the closed partner was active, go back to partner list
            if (viewModel.ActiveWhisperPartner.Value == null)
            {
                ApplyChannelState("whisper");
            }
        }

        // ── Settings ──

        private void OnSettingsClicked(ClickEvent evt)
        {
            settingsFactory?.Open();
        }

        // ── Input handling ──

        private void OnSendClicked()
        {
            if (viewModel.IsAddMode)
            {
                string name = chatInput?.value?.Trim();
                if (string.IsNullOrEmpty(name))
                {
                    chatInput?.Focus();
                    return;
                }
                viewModel.AddWhisperPartner(name);
                string newKey = viewModel.ActiveWhisperPartner.Value;
                if (newKey != null)
                {
                    EnsureWhisperPanel(newKey);
                    EnsureWhisperSubItem(newKey);
                    ApplyChannelState("whisper");
                }
            }
            else
            {
                // TEMP: 서버 연동 전 임시 코드 — 입력한 메시지를 현재 채널에 바로 표시
                AppendLocalMessage();
            }

            if (chatInput != null)
            {
                chatInput.value = "";
            }
        }

        private void OnInputFocusIn(FocusInEvent evt)
        {
            addHint?.AddToClassList("hidden");
            if (chatInput != null)
            {
                chatInput.textEdition.placeholder = "";
            }
        }

        private void OnInputFocusOut(FocusOutEvent evt)
        {
            // Restore hint visibility if still in add-mode
            bool isAddMode = viewModel.IsAddMode;
            addHint?.EnableInClassList("hidden", !isAddMode);

            // Restore placeholder if input is empty
            if (chatInput != null && string.IsNullOrEmpty(chatInput.value))
            {
                chatInput.textEdition.placeholder = isAddMode
                    ? L("Loc_Chat_AddPartnerPlaceholder")
                    : L("Loc_Chat_InputPlaceholder");
            }
        }

        private void OnInputKeyDown(KeyDownEvent evt)
        {
            if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
            {
                evt.PreventDefault();
                OnSendClicked();
            }
        }

        // TEMP: 서버 연동 전 임시 코드 — 입력 메시지를 현재 채널에 즉시 추가
        private void AppendLocalMessage()
        {
            string text = chatInput?.value?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            var msg = new ChatMessage("", "sea", "나", null, false, "", text, null);
            VisualElement row = CreateMessageElement(msg, false);

            string channel = viewModel.ActiveChannel.Value;
            string activePartner = viewModel.ActiveWhisperPartner.Value;

            if (activePartner != null && whisperPanels.TryGetValue(activePartner, out ScrollView whisperSv))
            {
                row.AddToClassList("chat-popup__msg--whisper");
                whisperSv.Add(row);
                ScrollToBottom(whisperSv);
            }
            else if (channel == "world" && messagesWorld != null)
            {
                messagesWorld.Add(row);
                ScrollToBottom(messagesWorld);
            }
        }

        /// <summary>
        /// TEMP: Defers scroll-to-bottom by one frame so the layout engine
        /// has time to compute the new content size. Setting scrollOffset
        /// immediately after Add() causes rendering glitches.
        /// </summary>
        /// <summary>
        /// TEMP: Scrolls to the last child of the ScrollView. Uses
        /// ScrollTo which forces proper layout recalculation internally.
        /// </summary>
        private static void ScrollToBottom(ScrollView sv)
        {
            if (sv.contentContainer.childCount == 0)
            {
                return;
            }

            VisualElement lastChild = sv.contentContainer[sv.contentContainer.childCount - 1];
            sv.schedule.Execute(() => sv.ScrollTo(lastChild)).StartingIn(16);
        }

        // ── ScrollView drag-scroll setup ──

        private void EnableDragScroll()
        {
            if (messagesWorld != null) ScrollViewDragScroll.Enable(messagesWorld, ScrollAxis.Vertical);
            if (messagesSystem != null) ScrollViewDragScroll.Enable(messagesSystem, ScrollAxis.Vertical);
            if (partnerList != null) ScrollViewDragScroll.Enable(partnerList, ScrollAxis.Vertical);
        }

        // ── Locale ──

        protected override void OnLocaleChanged()
        {
            PopulateLabels();
        }
    }
}
