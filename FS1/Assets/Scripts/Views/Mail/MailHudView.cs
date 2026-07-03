using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Core;
using FS1.Core.Assets;
using FS1.Core.Navigation;
using FS1.Core.Toast;
using FS1.Core.UI;
using FS1.Models.Application;
using FS1.Network;
using FS1.ViewModels.Mail;
using MailData = FS1.Network.Mail;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Mail
{
    /// <summary>
    /// Full-screen Mail HUD View. Two-panel layout: left inbox list with
    /// scrollable mail rows, right detail panel showing the selected mail's
    /// title, sender, date, expiry, body, and attachments.
    ///
    /// Inherits <see cref="HudViewBase"/>: visibility is toggled via
    /// display:Flex/None by HudManager.NavigateTo/GoBack; locale changes
    /// fire <see cref="OnLocaleChanged"/> regardless of visibility.
    ///
    /// Layout/typography matches reference/claude_design/mail.html via
    /// mail-hud-view.uss. All mail data flows from <see cref="MailHudViewModel"/>
    /// which in turn delegates to <see cref="FS1.Models.MailStore"/>.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class MailHudView : HudViewBase
    {
        private MailHudViewModel viewModel;
        private IMailHudService mailHudService;
        private IItemIconService iconService;

        // Monotonically increasing version counter used to detect stale
        // async icon loads. Incremented before each RebuildInboxList /
        // UpdateAttachmentTray cycle. After await, the load checks whether
        // the version still matches — if not, the element has been recycled
        // and the texture must not be applied.
        private int iconLoadVersion;

        // ── Localization ──
        private const string LocTable = "CommonUI";

        // ── Runtime gradient textures (destroyed in OnDestroy) ──

        // Horizontal gold fade for the detail hero title band.
        // Replaces the flat background-color that USS cannot gradient.
        private Texture2D heroGradient;

        // Horizontal gold fade for the selected mail row highlight.
        private Texture2D selectedRowGradient;

        // ── Cached UI elements (queried once in Start) ──

        // Detail hero band — parent of detailTitle, receives the hero gradient.
        private VisualElement detailHero;

        // Inbox panel
        private Label inboxTitleLabel;
        private Label inboxCountLabel;
        private ScrollView inboxList;
        private Button receiveAllBtn;
        private Button deleteReadBtn;

        // Detail panel
        private VisualElement detailRoot;
        private Label detailTitle;
        private Label detailExpiryLabel;
        private Label detailAttachLabel;
        private Label detailFrom;
        private Label detailDate;
        private Label detailExpiry;
        private Label detailBody;
        private VisualElement detailAttach;
        private VisualElement detailAttachItems;
        private Button receiveBtn;

        private ICmsProvider cms;

        [Inject]
        public void Construct(
            MailHudViewModel viewModel,
            IMailHudService mailHudService,
            IItemIconService iconService,
            ICmsProvider cms)
        {
            this.viewModel = viewModel;
            this.mailHudService = mailHudService;
            this.iconService = iconService;
            this.cms = cms;
        }

        // Hide root in Awake (before UIDocument's first-frame paint) to
        // avoid a one-frame flash. The eager Resolve happens in
        // ProjectLifetimeScope.OnSceneLoaded so by the time Start runs
        // the UXML hierarchy is fully initialized.
        protected override void Awake()
        {
            base.Awake();
            root.style.display = DisplayStyle.None;
        }

        private void Start()
        {
            // Query all named elements from the UXML hierarchy.
            inboxTitleLabel = root.Q<Label>("mail-hud__inbox-title");
            inboxCountLabel = root.Q<Label>("mail-hud__inbox-count");
            inboxList = root.Q<ScrollView>("mail-hud__inbox-list");
            receiveAllBtn = root.Q<Button>("mail-hud__receive-all-btn");
            deleteReadBtn = root.Q<Button>("mail-hud__delete-read-btn");

            detailRoot = root.Q<VisualElement>("mail-hud__detail");
            detailTitle = root.Q<Label>("mail-hud__detail-title");
            detailFrom = root.Q<Label>("mail-hud__detail-from");
            detailDate = root.Q<Label>("mail-hud__detail-date");
            detailExpiry = root.Q<Label>("mail-hud__detail-expiry");
            detailExpiryLabel = root.Q<Label>("mail-hud__detail-expiry-label");
            detailBody = root.Q<Label>("mail-hud__detail-body");
            detailAttach = root.Q<VisualElement>("mail-hud__detail-attach");
            detailAttachLabel = root.Q<Label>("mail-hud__detail-attach-label");
            detailAttachItems = root.Q<VisualElement>("mail-hud__detail-attach-items");
            receiveBtn = root.Q<Button>("mail-hud__receive-btn");

            // Query the hero band (parent of detailTitle) for gradient application.
            detailHero = root.Q<VisualElement>(className: "mail-hud__detail-hero");

            // Generate runtime gradient textures that USS cannot express
            // (linear-gradient is not supported). Both fade gold from left
            // to right with different opacity ranges matching the HTML reference.
            heroGradient = UssGradient.CreateHorizontal(
                new Color(210f / 255, 178f / 255, 80f / 255, 0.04f),
                new Color(210f / 255, 178f / 255, 80f / 255, 0.0f));

            selectedRowGradient = UssGradient.CreateHorizontal(
                new Color(246f / 255, 196f / 255, 83f / 255, 0.03f),
                new Color(246f / 255, 196f / 255, 83f / 255, 0.01f));

            // Apply the hero gradient to the detail title band.
            if (detailHero != null)
            {
                detailHero.style.backgroundImage = new StyleBackground(heroGradient);
            }

            // Set localized static text on first load.
            RefreshLocale();

            // Enable mouse drag-to-scroll on the inbox list (UI Toolkit
            // does not natively support mouse drag — see UI_TOOLKIT.md §3).
            if (inboxList != null)
            {
                ScrollViewDragScroll.Enable(inboxList, ScrollAxis.Vertical);
            }

            // Bind button click handlers.
            if (receiveAllBtn != null)
            {
                receiveAllBtn.clicked += OnReceiveAllClicked;
            }
            if (deleteReadBtn != null)
            {
                deleteReadBtn.clicked += OnDeleteReadClicked;
            }
            if (receiveBtn != null)
            {
                receiveBtn.clicked += OnReceiveClicked;
            }

            // Subscribe to ViewModel state changes to repaint when mails
            // or selection change.
            if (viewModel != null)
            {
                viewModel.StateChanged += OnStateChanged;
            }

            // Initial paint with whatever data is already in the store
            // (PostLoginGameStateLoader fetches mail status at login).
            RebuildAll();
        }

        private void OnDestroy()
        {
            if (receiveAllBtn != null)
            {
                receiveAllBtn.clicked -= OnReceiveAllClicked;
            }
            if (deleteReadBtn != null)
            {
                deleteReadBtn.clicked -= OnDeleteReadClicked;
            }
            if (receiveBtn != null)
            {
                receiveBtn.clicked -= OnReceiveClicked;
            }

            if (viewModel != null)
            {
                viewModel.StateChanged -= OnStateChanged;
            }

            // Destroy runtime gradient textures to free GPU memory.
            if (heroGradient != null)
            {
                UnityEngine.Object.Destroy(heroGradient);
            }
            if (selectedRowGradient != null)
            {
                UnityEngine.Object.Destroy(selectedRowGradient);
            }
        }

        // ───────────────────── HudViewBase hooks ─────────────────────

        /// <summary>
        /// Called each time the mail HUD is navigated to (opened). Triggers
        /// a full repaint so stale data from a previous session is refreshed.
        /// </summary>
        protected override void OnEnterHud(object shortcut)
        {
            // Reset scroll position so the user starts at the top of the
            // inbox list each time the mail HUD opens.
            if (inboxList != null)
            {
                inboxList.scrollOffset = Vector2.zero;
            }

            RebuildAll();
        }

        protected override object OnLeaveHud()
        {
            return null;
        }

        /// <summary>
        /// ESC / system back closes mail via the service so IsActive stays
        /// in sync with the navigation stack.
        /// </summary>
        public override bool OnBackRequested()
        {
            mailHudService.Close();
            return true;
        }

        /// <summary>
        /// Locale changed — refresh all static labels from the CommonUI
        /// localization table.
        /// </summary>
        protected override void OnLocaleChanged()
        {
            RefreshLocale();
        }

        /// <summary>
        /// Populates all static labels from the CommonUI localization table.
        /// Called from Start() and OnLocaleChanged().
        /// </summary>
        private void RefreshLocale()
        {
            var db = LocalizationSettings.StringDatabase;
            if (inboxTitleLabel != null)
                inboxTitleLabel.text = db.GetLocalizedString(LocTable, "Loc_Mail_Inbox");
            if (receiveAllBtn != null)
                receiveAllBtn.text = db.GetLocalizedString(LocTable, "Loc_Mail_ReceiveAll");
            if (deleteReadBtn != null)
                deleteReadBtn.text = db.GetLocalizedString(LocTable, "Loc_Mail_DeleteRead");
            if (detailExpiryLabel != null)
                detailExpiryLabel.text = db.GetLocalizedString(LocTable, "Loc_Mail_Expiry");
            if (detailAttachLabel != null)
                detailAttachLabel.text = db.GetLocalizedString(LocTable, "Loc_Mail_Attachment");
            if (receiveBtn != null)
                receiveBtn.text = db.GetLocalizedString(LocTable, "Loc_Mail_ReceiveAttachment");
        }

        // ───────────────────── Event handlers ─────────────────────

        private void OnStateChanged()
        {
            RebuildAll();
        }

        private void OnReceiveAllClicked()
        {
            // No client storage-cap pre-flight here (unlike single 받기): the server's
            // mail/receiveAll is a per-mail claim-what-fits loop that SKIPS — not rejects — any
            // mail that would overflow storage and returns the partial grant. A client aggregate
            // block would only convert that partial success into a total no-op, so receiveAll is
            // left to the authority. (Single mail/receive IS all-or-nothing on the server, so
            // OnReceiveClicked keeps its GetReceiveBlockKey storage-cap guard.)
            viewModel.ReceiveAllAsync().Forget();
        }

        private void OnDeleteReadClicked()
        {
            viewModel.DeleteReadMailsAsync().Forget();
        }

        private void OnReceiveClicked()
        {
            MailData selected = viewModel.SelectedMail;
            if (selected == null)
            {
                return;
            }

            // Same storage-cap pre-flight as 모두 받기, scoped to this single mail's Goods attachment.
            string blockKey = viewModel.GetReceiveBlockKey(selected.MailId);
            if (blockKey != null)
            {
                ToastMsg.Show(CmsLocalization.Get("ConstraintMessage", blockKey, blockKey));
                return;
            }

            viewModel.ReceiveMailAsync(selected.MailId).Forget();
        }

        // ───────────────────── Rebuild / paint ─────────────────────

        /// <summary>
        /// Full repaint: rebuild the inbox mail row list, update the count
        /// label, and refresh the detail panel with the selected mail.
        /// </summary>
        private void RebuildAll()
        {
            if (viewModel == null)
            {
                return;
            }

            // Invalidate any in-flight icon loads from a previous rebuild
            // so stale textures are never applied to recycled elements.
            int currentVersion = ++iconLoadVersion;

            RebuildInboxList(currentVersion);
            UpdateCountLabel();
            UpdateDetailPanel(currentVersion);
        }

        /// <summary>
        /// Update the inbox count label to show "unread / total".
        /// </summary>
        private void UpdateCountLabel()
        {
            if (inboxCountLabel == null)
            {
                return;
            }

            inboxCountLabel.text = $"{viewModel.TotalCount}/{Cms.MailboxSize.Value}";
        }

        /// <summary>
        /// Rebuild the inbox list by creating a VisualElement row for each
        /// mail in the ViewModel's sorted list. Clears and repopulates the
        /// ScrollView's content container on each call.
        /// </summary>
        private void RebuildInboxList(int version)
        {
            if (inboxList == null)
            {
                return;
            }

            VisualElement container = inboxList.contentContainer;
            container.Clear();

            IReadOnlyList<MailData> mails = viewModel.Mails;
            MailId? selectedId = viewModel.SelectedMailId.Value;

            for (int i = 0; i < mails.Count; i++)
            {
                MailData mail = mails[i];
                VisualElement row = CreateMailRow(mail, selectedId, version);
                container.Add(row);
            }
        }

        /// <summary>
        /// Create a single mail row element for the inbox list.
        ///
        /// Layout:  [dot] [body: title + expiry] [reward chip]
        ///
        /// Classes added:
        ///   - mail-hud__mail-row (always)
        ///   - mail-hud__mail-row--selected (if this mail is selected)
        ///   - mail-hud__mail-row--read (if state != Unread)
        /// </summary>
        private VisualElement CreateMailRow(MailData mail, MailId? selectedId, int version)
        {
            bool isSelected = selectedId.HasValue && mail.MailId == selectedId.Value;
            bool isRead = mail.State != EMailState.Unread;

            var row = new VisualElement();
            row.AddToClassList("mail-hud__mail-row");
            if (isSelected)
            {
                row.AddToClassList("mail-hud__mail-row--selected");

                // Orange diamond marker at the top-right corner, matching
                // the HTML reference design. The row uses overflow:hidden
                // (set in USS) so diamond edges are clipped cleanly.
                // Orange diamond positioned half-outside the row's top-right
                // corner. With overflow:hidden on the row (USS), only the
                // bottom-left triangle portion is visible — matching the HTML
                // reference's ::after pseudo-element effect.
                var diamond = new VisualElement();
                diamond.style.position = Position.Absolute;
                diamond.style.right = -12;
                diamond.style.top = -12;
                diamond.style.width = 24;
                diamond.style.height = 24;
                diamond.style.backgroundColor = new Color(1f, 0.54f, 0.16f, 1f);
                diamond.style.rotate = new StyleRotate(new Rotate(45f));
                row.Add(diamond);
            }
            if (isRead)
            {
                row.AddToClassList("mail-hud__mail-row--read");
            }

            // Unread indicator dot.
            var dot = new VisualElement();
            dot.AddToClassList("mail-hud__mail-dot");
            row.Add(dot);

            // Body column: title + expiry.
            var body = new VisualElement();
            body.AddToClassList("mail-hud__mail-body");

            var title = new Label(mail.Title ?? "");
            title.AddToClassList("mail-hud__mail-title");
            body.Add(title);

            string expiryText = viewModel.GetFormattedExpiry(mail);
            if (!string.IsNullOrEmpty(expiryText))
            {
                var expiry = new Label(expiryText);
                expiry.AddToClassList("mail-hud__mail-expiry");
                body.Add(expiry);
            }

            row.Add(body);

            // Reward chip preview (only if the mail has attachments).
            // Shows the first attached item's CMS icon + amount text.
            if (viewModel.HasAttachment(mail))
            {
                var reward = new VisualElement();
                reward.AddToClassList("mail-hud__mail-reward");

                // Item icon — only added when CMS has an Image address.
                StackDropItem firstItem = mail.AttachedItems[0];
                CmsItemRow rewardItemRow = cms.GetItem(firstItem.No.Value);
                if (rewardItemRow != null && !string.IsNullOrEmpty(rewardItemRow.Image))
                {
                    var rewardIcon = new VisualElement();
                    rewardIcon.AddToClassList("mail-hud__detail-attach-icon");
                    reward.Add(rewardIcon);
                    LoadItemIcon(rewardIcon, rewardItemRow.Image, version);
                }

                string previewText = NumberFormatter.FormatCompact(firstItem.Amount.Value);
                var rewardLabel = new Label(previewText);
                rewardLabel.AddToClassList("mail-hud__mail-reward-text");
                reward.Add(rewardLabel);

                row.Add(reward);
            }

            // Click handler: select this mail in the ViewModel.
            MailId mailId = mail.MailId;
            row.RegisterCallback<ClickEvent>(evt => viewModel.SelectMail(mailId));

            return row;
        }

        /// <summary>
        /// Update the detail panel with the currently selected mail's data.
        /// If no mail is selected, hides the detail content elements.
        /// </summary>
        private void UpdateDetailPanel(int version)
        {
            MailData selected = viewModel.SelectedMail;

            if (selected == null)
            {
                // No selection: hide detail content, show empty state.
                SetDetailVisible(false);
                UpdateReceiveButton(null);
                return;
            }

            SetDetailVisible(true);

            // Title
            if (detailTitle != null)
            {
                detailTitle.text = selected.Title ?? "";
            }

            // Sender name
            if (detailFrom != null)
            {
                detailFrom.text = viewModel.GetSenderName(selected);
            }

            // Date
            if (detailDate != null)
            {
                detailDate.text = viewModel.GetFormattedDate(selected);
            }

            // Expiry
            if (detailExpiry != null)
            {
                detailExpiry.text = viewModel.GetFormattedExpiry(selected);
            }

            // Body text — formatted via CMS BodyFormatType rules.
            if (detailBody != null)
            {
                detailBody.text = viewModel.GetFormattedBody(selected);
            }

            // Attachments
            UpdateAttachmentTray(selected, version);

            // Receive button state
            UpdateReceiveButton(selected);
        }

        /// <summary>
        /// Toggle visibility of the detail panel's content elements.
        /// When no mail is selected, the frame is empty.
        /// </summary>
        private void SetDetailVisible(bool visible)
        {
            DisplayStyle display = visible ? DisplayStyle.Flex : DisplayStyle.None;

            // Toggle all detail content sections so the frame shows either
            // full mail content or an empty state.
            var parent = detailTitle?.parent;
            if (parent != null) parent.style.display = display;

            var metaParent = detailFrom?.parent?.parent;
            if (metaParent != null) metaParent.style.display = display;

            var bodyScroll = detailBody?.parent;
            if (bodyScroll != null) bodyScroll.style.display = display;

            if (detailAttach != null) detailAttach.style.display = display;
        }

        /// <summary>
        /// Populate the attachment tray with chips for each attached item.
        /// Hides the tray entirely if the selected mail has no attachments.
        /// </summary>
        private void UpdateAttachmentTray(MailData mail, int version)
        {
            if (detailAttach == null || detailAttachItems == null)
            {
                return;
            }

            bool hasItems = viewModel.HasAttachment(mail);
            detailAttach.style.display = hasItems ? DisplayStyle.Flex : DisplayStyle.None;

            if (!hasItems)
            {
                return;
            }

            detailAttachItems.Clear();

            for (int i = 0; i < mail.AttachedItems.Count; i++)
            {
                StackDropItem item = mail.AttachedItems[i];
                VisualElement chip = CreateAttachmentChip(item, version);
                detailAttachItems.Add(chip);
            }
        }

        /// <summary>
        /// Create a single attachment chip element showing the item's CMS icon
        /// (loaded async via Addressables) and the amount text below it.
        /// </summary>
        private VisualElement CreateAttachmentChip(StackDropItem item, int version)
        {
            // Chip is a square frame with icon centered + count at bottom-right.
            var chip = new VisualElement();
            chip.AddToClassList("mail-hud__detail-attach-chip");

            // Icon fills the chip center.
            CmsItemRow itemRow = cms.GetItem(item.No.Value);
            if (itemRow != null && !string.IsNullOrEmpty(itemRow.Image))
            {
                var iconContainer = new VisualElement();
                iconContainer.AddToClassList("mail-hud__detail-attach-icon");
                chip.Add(iconContainer);
                LoadItemIcon(iconContainer, itemRow.Image, version);
            }

            // Count label at bottom-right corner (absolute positioned).
            var text = new Label(NumberFormatter.FormatCompact(item.Amount.Value));
            text.AddToClassList("mail-hud__detail-attach-chip-text");
            chip.Add(text);

            return chip;
        }


        /// <summary>
        /// Fire-and-forget async icon load via <see cref="IItemIconService"/>.
        /// After the await completes, the captured <paramref name="version"/>
        /// is compared against <see cref="iconLoadVersion"/>. If the list has
        /// been rebuilt in the meantime (version mismatch), the texture is
        /// not applied — preventing a stale load from overwriting a newer
        /// element's content.
        /// </summary>
        private async void LoadItemIcon(VisualElement container, string imageAddress, int version)
        {
            try
            {
                Texture2D tex = await iconService.LoadIconAsync(imageAddress);
                if (tex != null && version == iconLoadVersion)
                {
                    container.style.backgroundImage = new StyleBackground(tex);
                }
            }
            catch (OperationCanceledException)
            {
                // Normal — the icon load was cancelled on teardown / list rebuild. Ignore.
            }
            catch (Exception e)
            {
                // A real load failure (bad address key / missing asset) — surface it instead of
                // swallowing. Non-fatal (best-effort icon), so warn rather than throw.
                Debug.LogWarning(
                    $"[MailHudView] item icon load failed for '{imageAddress}': {e.Message}");
            }
        }

        /// <summary>
        /// Update the "첨부 물품 받기" button state based on the selected mail.
        /// Disabled when no mail is selected, mail has no attachment, or
        /// the reward has already been received.
        /// </summary>
        private void UpdateReceiveButton(MailData mail)
        {
            if (receiveBtn == null)
            {
                return;
            }

            bool canReceive = mail != null && viewModel.CanReceive(mail);

            if (canReceive)
            {
                receiveBtn.RemoveFromClassList("mail-hud__btn-pill--disabled");
                receiveBtn.SetEnabled(true);
            }
            else
            {
                receiveBtn.AddToClassList("mail-hud__btn-pill--disabled");
                receiveBtn.SetEnabled(false);
            }
        }
    }
}
