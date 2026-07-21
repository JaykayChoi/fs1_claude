using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core;
using FS1.Core.Assets;
using FS1.Core.Navigation;
using FS1.Core.Toast;
using FS1.Core.UI;
using FS1.Factories;
using FS1.Models.Application;
using FS1.Network;
using FS1.ViewModels.Guild;
using FS1.Views.Port;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;
using CoGuild = FS1.Network.Guild;

namespace FS1.Views.Guild
{
    /// <summary>
    /// Full-screen 길드 (guild) HUD — the IN-GUILD view only. A focused overlay (Auction/Mail
    /// pattern): the shared chrome supplies the gold pill + centered "길드" title + close X, so this
    /// UXML carries NO title/close markup. Left rail of 5 tabs: 길드정보 / 길드원 / 창고 / 가입신청 /
    /// 알림. A player NOT in a guild never reaches this HUD — the guild button routes them to the
    /// GuildJoinPopupView instead (GuildHudService.Open).
    ///
    /// Layout mirrors reference/claude_design/guild/project/길드 UI.dc.html: the body fills the screen
    /// edge-to-edge; 길드정보 shows a hero (emblem + name + Lv/master chips + exp bar) over a 4-stat
    /// grid, notice card, and permissions bar; 창고 is a two-column vault (guild storage + the player's
    /// own inventory) where clicking an item deposits/withdraws it. All font sizes are ≥ 22px.
    ///
    /// 가입신청 and 알림 are manager-only tabs; the emblem/notice edit buttons, disband, and the
    /// per-member manage menu are role-gated too. Three inline absolute-overlay modals (emblem /
    /// notice / member-manage) live in this document — ESC closes the topmost open modal first, then
    /// the HUD.
    ///
    /// All state + guard logic lives in <see cref="GuildHudViewModel"/> (store-less, backend-wired);
    /// this View only queries elements, paints, and forwards clicks. SF-3: in the localbackend build
    /// the social graph is online-only, so members/applicants/notices come back empty and the per-tab
    /// empty states render — the View treats that identically to a genuinely empty guild. The guild
    /// vault (창고) is NOT social — it works in both modes (the solo master's own shared storage).
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class GuildHudView : HudViewBase
    {
        private const string LocTable = "CommonUI";

        private enum GuildTab
        {
            Info,
            Members,
            Vault,
            Applicants,
            Notices,
        }

        private GuildHudViewModel viewModel;
        private IGuildHudService guildHudService;
        private IItemIconService iconService;
        private ICmsProvider cms;
        // Shared confirm dialog for the destructive 탈퇴 / 해산 actions (disband is irreversible).
        private ConfirmPopupFactory confirmPopupFactory;
        // Shared quantity popup for a vault move (deposit/withdraw) — same popup the storage popup uses.
        private ItemQuantityPopupFactory itemQuantityPopupFactory;

        // Vault drag-to-move (mirrors StoragePopupView): a goods cell can be dragged across the
        // guild-storage ↔ my-inventory boundary. Mouse/pen arms on 8px travel; touch on a ~0.3s
        // long-press (so a swipe still scrolls the grid). The ghost follows the pointer while dragging.
        private const float MoveDragThreshold = 8f;
        private const int TouchLongPressMs = 300;
        // Vault cell size (must match .guild-hud__vault-cell in USS) — used to size the drag ghost.
        private const float VaultCellSize = 118f;
        // The translucent ghost that follows the pointer during a drag; null when idle. Direct child
        // of root so it is never clipped by a grid ScrollView as it crosses the column boundary.
        private VisualElement dragGhost;
        private float dragGhostHalf;
        // The currently-scheduled touch long-press timer, tracked so it can be cancelled on leave/destroy.
        private IVisualElementScheduledItem activeLongPress;

        private GuildTab activeTab = GuildTab.Info;

        private VisualElement body;

        // ── Rail tabs ──
        private Button tabInfo;
        private Button tabMembers;
        private Button tabVault;
        private Button tabApplicants;
        private Button tabNotices;
        private Label tabApplicantsBadge;

        // ── Panels ──
        private VisualElement panelInfo;
        private VisualElement panelMembers;
        private VisualElement panelVault;
        private VisualElement panelApplicants;
        private VisualElement panelNotices;

        // ── Info panel ──
        private VisualElement emblem;
        private Label gname;
        private Label glevel;
        private Label gmasterChip;
        private Label gmaster;
        private Label expLabel;
        private Label expValue;
        private VisualElement expFill;
        private Label statMembersLabel;
        private Label statMembersValue;
        private Label statSlotsLabel;
        private Label statSlotsValue;
        private Label statLevelLabel;
        private Label statLevelValue;
        private Label statPolicyLabel;
        private Label statPolicyValue;
        private Button emblemEdit;
        private Label noticeTitle;
        private Button noticeEdit;
        private Label noticeText;
        private Label permRole;
        private Label permNote;
        private Button leaveButton;
        private Button disbandButton;

        // ── Members panel ──
        private Label membersTitle;
        private Label membersCount;
        private Label membersColName;
        private Label membersColRole;
        private Label membersColLevel;
        private Label membersColContrib;
        private Label membersColJoin;
        private ScrollView membersList;
        private Label membersEmpty;

        // ── Vault panel (2-column) ──
        private Label vaultTitle;
        private Label vaultNote;
        private VisualElement vaultGuildCol;
        private Label vaultGuildTitle;
        private Label vaultGuildCount;
        private VisualElement vaultGuildGrid;
        private Label vaultGuildFoot;
        private VisualElement vaultMineCol;
        private Label vaultMineTitle;
        private Label vaultMineCount;
        private VisualElement vaultMineGrid;
        private Label vaultMineFoot;

        // ── Applicants panel ──
        private Label applicantsTitle;
        private Label applicantsCount;
        private ScrollView applicantsList;
        private Label applicantsEmpty;

        // ── Notices panel ──
        private Label noticesTitle;
        private ScrollView noticesList;
        private Label noticesEmpty;

        // ── Emblem modal ──
        private VisualElement emblemModal;
        private Label emTitle;
        private Button emClose;
        private VisualElement emGrid;

        // ── Notice modal ──
        private VisualElement noticeModal;
        private Label nmTitle;
        private Button nmClose;
        private TextField nmInput;
        private Button nmCancel;
        private Button nmConfirm;

        // ── Manage modal ──
        private VisualElement manageModal;
        private Label mmName;
        private Button mmClose;
        private Button mmAppointVice;
        private Button mmRemoveVice;
        private Button mmTransfer;
        private Button mmKick;
        private UserId manageTarget;
        private EGuildRole manageTargetRole;

        // Per-list icon-load cancellation so a rebuild never binds a stale texture to a row/cell.
        private CancellationTokenSource vaultIconCts;
        private CancellationTokenSource emblemIconCts;
        private CancellationTokenSource emGridIconCts;

        [Inject]
        public void Construct(
            GuildHudViewModel viewModel,
            IGuildHudService guildHudService,
            IItemIconService iconService,
            ICmsProvider cms,
            ConfirmPopupFactory confirmPopupFactory,
            ItemQuantityPopupFactory itemQuantityPopupFactory)
        {
            this.viewModel = viewModel;
            this.guildHudService = guildHudService;
            this.iconService = iconService;
            this.cms = cms;
            this.confirmPopupFactory = confirmPopupFactory;
            this.itemQuantityPopupFactory = itemQuantityPopupFactory;
        }

        protected override void Awake()
        {
            base.Awake();
            // Hide before the UIDocument's first paint to avoid a one-frame flash; the eager
            // Resolve in ProjectLifetimeScope.OnSceneLoaded guarantees Start has run before Open().
            root.style.display = DisplayStyle.None;
        }

        private void Start()
        {
            QueryElements();
            WireEvents();
            SetupScrolls();
            SubscribeViewModel();
            RefreshLocale();
        }

        private void OnDestroy()
        {
            UnsubscribeViewModel();
            CancelIconLoads();
            CancelLongPress();
            RemoveGhost();
        }

        // ───────────────────── HudViewBase hooks ─────────────────────

        protected override void OnEnterHud(object shortcut)
        {
            CloseAllModals();
            activeTab = GuildTab.Info;
            RefreshAsync().Forget();
        }

        protected override object OnLeaveHud()
        {
            // Drop any in-progress vault drag + open tooltip when the HUD is left/closed.
            RemoveGhost();
            CancelLongPress();
            ItemTooltip.Hide();
            return null;
        }

        /// <summary>
        /// ESC / system back closes the topmost open modal first; with none open it closes the HUD
        /// via the service so IsActive stays in sync with the nav stack.
        /// </summary>
        public override bool OnBackRequested()
        {
            if (IsAnyModalOpen())
            {
                CloseAllModals();
                return true;
            }
            guildHudService.Close();
            return true;
        }

        protected override void OnLocaleChanged()
        {
            RefreshLocale();
            // Names / role labels are localized — repaint everything visible.
            RenderRoot();
        }

        // ───────────────────── Load ─────────────────────

        // Loads the caller's guild + members + vault, then repaints. The HUD is in-guild-only (the
        // guild button routes no-guild players to GuildJoinPopupView), so LoadAsync finds a guild
        // here. Manager tabs lazy-load their data when first entered (OnTabSelected).
        private async UniTaskVoid RefreshAsync()
        {
            await viewModel.LoadAsync();
        }

        // ───────────────────── Element query + wiring ─────────────────────

        private void QueryElements()
        {
            body = root.Q<VisualElement>("guild-hud__body");

            tabInfo = root.Q<Button>("guild-hud__tab-info");
            tabMembers = root.Q<Button>("guild-hud__tab-members");
            tabVault = root.Q<Button>("guild-hud__tab-vault");
            tabApplicants = root.Q<Button>("guild-hud__tab-applicants");
            tabNotices = root.Q<Button>("guild-hud__tab-notices");
            tabApplicantsBadge = root.Q<Label>("guild-hud__tab-applicants-badge");

            panelInfo = root.Q<VisualElement>("guild-hud__panel-info");
            panelMembers = root.Q<VisualElement>("guild-hud__panel-members");
            panelVault = root.Q<VisualElement>("guild-hud__panel-vault");
            panelApplicants = root.Q<VisualElement>("guild-hud__panel-applicants");
            panelNotices = root.Q<VisualElement>("guild-hud__panel-notices");

            emblem = root.Q<VisualElement>("guild-hud__emblem");
            gname = root.Q<Label>("guild-hud__gname");
            glevel = root.Q<Label>("guild-hud__glevel");
            gmasterChip = root.Q<Label>("guild-hud__gmaster-chip");
            gmaster = root.Q<Label>("guild-hud__gmaster");
            expLabel = root.Q<Label>("guild-hud__exp-label");
            expValue = root.Q<Label>("guild-hud__exp-value");
            expFill = root.Q<VisualElement>("guild-hud__exp-fill");
            statMembersLabel = root.Q<Label>("guild-hud__stat-members-label");
            statMembersValue = root.Q<Label>("guild-hud__stat-members-value");
            statSlotsLabel = root.Q<Label>("guild-hud__stat-slots-label");
            statSlotsValue = root.Q<Label>("guild-hud__stat-slots-value");
            statLevelLabel = root.Q<Label>("guild-hud__stat-level-label");
            statLevelValue = root.Q<Label>("guild-hud__stat-level-value");
            statPolicyLabel = root.Q<Label>("guild-hud__stat-policy-label");
            statPolicyValue = root.Q<Label>("guild-hud__stat-policy-value");
            emblemEdit = root.Q<Button>("guild-hud__emblem-edit");
            noticeTitle = root.Q<Label>("guild-hud__notice-title");
            noticeEdit = root.Q<Button>("guild-hud__notice-edit");
            noticeText = root.Q<Label>("guild-hud__notice-text");
            permRole = root.Q<Label>("guild-hud__perm-role");
            permNote = root.Q<Label>("guild-hud__perm-note");
            leaveButton = root.Q<Button>("guild-hud__leave");
            disbandButton = root.Q<Button>("guild-hud__disband");

            membersTitle = root.Q<Label>("guild-hud__members-title");
            membersCount = root.Q<Label>("guild-hud__members-count");
            membersColName = root.Q<Label>("guild-hud__members-col-name");
            membersColRole = root.Q<Label>("guild-hud__members-col-role");
            membersColLevel = root.Q<Label>("guild-hud__members-col-level");
            membersColContrib = root.Q<Label>("guild-hud__members-col-contrib");
            membersColJoin = root.Q<Label>("guild-hud__members-col-join");
            membersList = root.Q<ScrollView>("guild-hud__members-list");
            membersEmpty = root.Q<Label>("guild-hud__members-empty");

            vaultTitle = root.Q<Label>("guild-hud__vault-title");
            vaultNote = root.Q<Label>("guild-hud__vault-note");
            vaultGuildCol = root.Q<VisualElement>(className: "guild-hud__vault-col--guild");
            vaultMineCol = root.Q<VisualElement>(className: "guild-hud__vault-col--mine");
            vaultGuildTitle = root.Q<Label>("guild-hud__vault-guild-title");
            vaultGuildCount = root.Q<Label>("guild-hud__vault-guild-count");
            vaultGuildGrid = root.Q<VisualElement>("guild-hud__vault-guild-grid");
            vaultGuildFoot = root.Q<Label>("guild-hud__vault-guild-foot");
            vaultMineTitle = root.Q<Label>("guild-hud__vault-mine-title");
            vaultMineCount = root.Q<Label>("guild-hud__vault-mine-count");
            vaultMineGrid = root.Q<VisualElement>("guild-hud__vault-mine-grid");
            vaultMineFoot = root.Q<Label>("guild-hud__vault-mine-foot");

            applicantsTitle = root.Q<Label>("guild-hud__applicants-title");
            applicantsCount = root.Q<Label>("guild-hud__applicants-count");
            applicantsList = root.Q<ScrollView>("guild-hud__applicants-list");
            applicantsEmpty = root.Q<Label>("guild-hud__applicants-empty");

            noticesTitle = root.Q<Label>("guild-hud__notices-title");
            noticesList = root.Q<ScrollView>("guild-hud__notices-list");
            noticesEmpty = root.Q<Label>("guild-hud__notices-empty");

            emblemModal = root.Q<VisualElement>("guild-hud__emblem-modal");
            emTitle = root.Q<Label>("guild-hud__em-title");
            emClose = root.Q<Button>("guild-hud__em-close");
            emGrid = root.Q<VisualElement>("guild-hud__em-grid");

            noticeModal = root.Q<VisualElement>("guild-hud__notice-modal");
            nmTitle = root.Q<Label>("guild-hud__nm-title");
            nmClose = root.Q<Button>("guild-hud__nm-close");
            nmInput = root.Q<TextField>("guild-hud__nm-input");
            nmCancel = root.Q<Button>("guild-hud__nm-cancel");
            nmConfirm = root.Q<Button>("guild-hud__nm-confirm");

            manageModal = root.Q<VisualElement>("guild-hud__manage-modal");
            mmName = root.Q<Label>("guild-hud__mm-name");
            mmClose = root.Q<Button>("guild-hud__mm-close");
            mmAppointVice = root.Q<Button>("guild-hud__mm-appoint-vice");
            mmRemoveVice = root.Q<Button>("guild-hud__mm-remove-vice");
            mmTransfer = root.Q<Button>("guild-hud__mm-transfer");
            mmKick = root.Q<Button>("guild-hud__mm-kick");
        }

        private void WireEvents()
        {
            if (tabInfo != null) tabInfo.clicked += () => OnTabSelected(GuildTab.Info);
            if (tabMembers != null) tabMembers.clicked += () => OnTabSelected(GuildTab.Members);
            if (tabVault != null) tabVault.clicked += () => OnTabSelected(GuildTab.Vault);
            if (tabApplicants != null) tabApplicants.clicked += () => OnTabSelected(GuildTab.Applicants);
            if (tabNotices != null) tabNotices.clicked += () => OnTabSelected(GuildTab.Notices);

            if (emblemEdit != null) emblemEdit.clicked += OpenEmblemModal;
            if (emblem != null) emblem.RegisterCallback<ClickEvent>(_ => { if (viewModel.IsManager) OpenEmblemModal(); });
            if (noticeEdit != null) noticeEdit.clicked += OpenNoticeModal;
            if (leaveButton != null) leaveButton.clicked += OnLeaveClicked;
            if (disbandButton != null) disbandButton.clicked += OnDisbandClicked;

            // Emblem modal.
            if (emClose != null) emClose.clicked += CloseAllModals;
            RegisterBackdropClose(emblemModal);

            // Notice modal.
            if (nmClose != null) nmClose.clicked += CloseAllModals;
            if (nmCancel != null) nmCancel.clicked += CloseAllModals;
            if (nmConfirm != null) nmConfirm.clicked += OnNoticeConfirmClicked;
            RegisterBackdropClose(noticeModal);

            // Manage modal.
            if (mmClose != null) mmClose.clicked += CloseAllModals;
            if (mmAppointVice != null) mmAppointVice.clicked += () => RunManageAction(viewModel.AppointViceAsync(manageTarget));
            if (mmRemoveVice != null) mmRemoveVice.clicked += () => RunManageAction(viewModel.RemoveViceAsync(manageTarget));
            if (mmTransfer != null) mmTransfer.clicked += () => RunManageAction(viewModel.TransferMasterAsync(manageTarget));
            if (mmKick != null) mmKick.clicked += () => RunManageAction(viewModel.KickAsync(manageTarget));
            RegisterBackdropClose(manageModal);
        }

        // Backdrop click (on the modal overlay itself, not its inner panel) closes all modals.
        private void RegisterBackdropClose(VisualElement modal)
        {
            if (modal == null)
            {
                return;
            }
            modal.RegisterCallback<ClickEvent>(evt =>
            {
                if (evt.target == modal)
                {
                    CloseAllModals();
                }
            });
        }

        private void SetupScrolls()
        {
            EnableDragScroll(membersList);
            EnableDragScroll(applicantsList);
            EnableDragScroll(noticesList);
            EnableDragScroll(root.Q<ScrollView>("guild-hud__vault-guild-scroll"));
            EnableDragScroll(root.Q<ScrollView>("guild-hud__vault-mine-scroll"));
            EnableDragScroll(root.Q<ScrollView>("guild-hud__em-scroll"));
        }

        private static void EnableDragScroll(ScrollView sv)
        {
            if (sv == null)
            {
                return;
            }
            sv.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            ScrollViewDragScroll.Enable(sv, ScrollAxis.Vertical);
        }

        private void SubscribeViewModel()
        {
            viewModel.GuildChanged += OnGuildChanged;
            viewModel.MembersChanged += RenderMembers;
            viewModel.VaultChanged += RenderVault;
            viewModel.ApplicantsChanged += RenderApplicants;
            viewModel.NoticesChanged += RenderNotices;
            viewModel.Toast += OnToast;
        }

        private void UnsubscribeViewModel()
        {
            if (viewModel == null)
            {
                return;
            }
            viewModel.GuildChanged -= OnGuildChanged;
            viewModel.MembersChanged -= RenderMembers;
            viewModel.VaultChanged -= RenderVault;
            viewModel.ApplicantsChanged -= RenderApplicants;
            viewModel.NoticesChanged -= RenderNotices;
            viewModel.Toast -= OnToast;
        }

        private void OnToast(string message)
        {
            ToastMsg.Show(message);
        }

        // ───────────────────── Localized static text ─────────────────────

        private void RefreshLocale()
        {
            SetTabText(tabInfo, "Loc_Guild_Tab_Info", "길드정보");
            SetTabText(tabMembers, "Loc_Guild_Tab_Members", "길드원");
            SetTabText(tabVault, "Loc_Guild_Tab_Vault", "창고");
            SetTabText(tabApplicants, "Loc_Guild_Tab_Applicants", "가입신청");
            SetTabText(tabNotices, "Loc_Guild_Tab_Notices", "알림");

            // Info tab.
            SetText(gmasterChip, L("Loc_Guild_Role_Master", "길드장"));
            SetText(expLabel, L("Loc_Guild_NextLevel", "다음 레벨까지"));
            SetText(statMembersLabel, L("Loc_Guild_Stat_Members", "길드원"));
            SetText(statSlotsLabel, L("Loc_Guild_Stat_Slots", "창고 슬롯"));
            SetText(statLevelLabel, L("Loc_Guild_Stat_Level", "레벨"));
            SetText(statPolicyLabel, L("Loc_Guild_Stat_Policy", "가입 정책"));
            SetText(emblemEdit, L("Loc_Guild_ChangeEmblem", "엠블럼 변경"));
            SetText(noticeTitle, L("Loc_Guild_Notice", "길드 공지"));
            SetText(noticeEdit, L("Loc_Guild_EditNotice", "공지 수정"));
            SetText(permNote, L("Loc_Guild_Perm_Note", "엠블럼 변경·해산은 마스터/부마스터 권한입니다."));
            SetText(leaveButton, L("Loc_Guild_Leave", "길드 탈퇴"));
            SetText(disbandButton, L("Loc_Guild_Disband", "길드 해산"));

            // Members tab.
            SetText(membersTitle, L("Loc_Guild_Members_Title", "길드원 관리"));
            SetText(membersColName, L("Loc_Guild_Col_Name", "이름"));
            SetText(membersColRole, L("Loc_Guild_Col_Role", "직책"));
            SetText(membersColLevel, L("Loc_Guild_Col_Level", "레벨"));
            SetText(membersColContrib, L("Loc_Guild_Col_Contribution", "기여도"));
            SetText(membersColJoin, L("Loc_Guild_Col_Join", "가입일"));
            SetText(membersEmpty, L("Loc_Guild_Members_Empty", "길드원이 없습니다."));

            // Vault tab.
            SetText(vaultTitle, L("Loc_Guild_Vault", "길드 창고"));
            SetText(vaultNote, L("Loc_Guild_Vault_Note", "아이템을 클릭하거나 드래그해 이동 · 소모성 아이템만 보관 가능"));
            SetText(vaultGuildTitle, L("Loc_Guild_Vault", "길드 창고"));
            SetText(vaultMineTitle, L("Loc_Guild_MyStorage", "내 보관함"));
            SetText(vaultGuildFoot, L("Loc_Guild_Vault_GuildFoot", "창고 아이템을 클릭하거나 내 보관함으로 드래그해 이동합니다."));
            SetText(vaultMineFoot, L("Loc_Guild_Vault_MineFoot", "개인 아이템을 클릭하거나 길드 창고로 드래그해 이동합니다. 장비 등 고유 아이템은 보관할 수 없습니다."));

            // Applicants / notices tabs.
            SetText(applicantsTitle, L("Loc_Guild_Applicants_Title", "가입 신청"));
            SetText(applicantsEmpty, L("Loc_Guild_Applicants_Empty", "가입 신청이 없습니다."));
            SetText(noticesTitle, L("Loc_Guild_Notices_Title", "알림"));
            SetText(noticesEmpty, L("Loc_Guild_Notices_Empty", "새 알림이 없습니다."));

            SetText(emTitle, L("Loc_Guild_ChangeEmblem", "엠블럼 변경"));

            SetText(nmTitle, L("Loc_Guild_EditNotice", "공지 편집"));
            SetText(nmCancel, L("Loc_Guild_Cancel", "취소"));
            SetText(nmConfirm, L("Loc_Guild_Save", "저장"));

            SetText(mmAppointVice, L("Loc_Guild_AppointVice", "부길드장 임명"));
            SetText(mmRemoveVice, L("Loc_Guild_RemoveVice", "부길드장 해제"));
            SetText(mmTransfer, L("Loc_Guild_TransferMaster", "길드장 위임"));
            SetText(mmKick, L("Loc_Guild_Kick", "추방"));
        }

        // ───────────────────── Root render (membership + active tab) ─────────────────────

        private void OnGuildChanged()
        {
            // A successful Leave/Disband flips hasGuild to false while the HUD is open (the HUD is
            // in-guild-only — opened only for members). Close it so the player is not stranded on a
            // blank overlay; Close() is idempotent (no-op if the HUD is not active).
            if (!viewModel.HasGuild)
            {
                guildHudService.Close();
                return;
            }
            RenderRoot();
        }

        private void RenderRoot()
        {
            // The HUD is in-guild-only (routing sends no-guild players to the join popup); the guard
            // keeps the body hidden if it is ever opened without a guild.
            bool hasGuild = viewModel.HasGuild;
            SetHidden(body, !hasGuild);
            if (hasGuild)
            {
                RenderRail();
                RenderInfo();
                RenderActiveTab();
            }
        }

        // Manager-only tabs (가입신청 / 알림) are hidden for ordinary members.
        private void RenderRail()
        {
            bool manager = viewModel.IsManager;
            SetHidden(tabApplicants, !manager);
            SetHidden(tabNotices, !manager);

            // A member currently sitting on a now-hidden manager tab falls back to 길드정보.
            if (!manager && (activeTab == GuildTab.Applicants || activeTab == GuildTab.Notices))
            {
                activeTab = GuildTab.Info;
            }

            tabInfo?.EnableInClassList("guild-hud__tab--active", activeTab == GuildTab.Info);
            tabMembers?.EnableInClassList("guild-hud__tab--active", activeTab == GuildTab.Members);
            tabVault?.EnableInClassList("guild-hud__tab--active", activeTab == GuildTab.Vault);
            tabApplicants?.EnableInClassList("guild-hud__tab--active", activeTab == GuildTab.Applicants);
            tabNotices?.EnableInClassList("guild-hud__tab--active", activeTab == GuildTab.Notices);
        }

        private void OnTabSelected(GuildTab tab)
        {
            activeTab = tab;
            RenderRail();
            RenderActiveTab();

            // Manager tabs lazy-load their server data on entry.
            if (tab == GuildTab.Applicants)
            {
                viewModel.LoadApplicantsAsync().Forget();
            }
            else if (tab == GuildTab.Notices)
            {
                viewModel.LoadNoticesAsync().Forget();
            }
        }

        private void RenderActiveTab()
        {
            SetHidden(panelInfo, activeTab != GuildTab.Info);
            SetHidden(panelMembers, activeTab != GuildTab.Members);
            SetHidden(panelVault, activeTab != GuildTab.Vault);
            SetHidden(panelApplicants, activeTab != GuildTab.Applicants);
            SetHidden(panelNotices, activeTab != GuildTab.Notices);

            switch (activeTab)
            {
                case GuildTab.Members:
                    RenderMembers();
                    break;
                case GuildTab.Vault:
                    RenderVault();
                    break;
                case GuildTab.Applicants:
                    RenderApplicants();
                    break;
                case GuildTab.Notices:
                    RenderNotices();
                    break;
                default:
                    break;
            }
        }

        // ───────────────────── Info panel ─────────────────────

        private void RenderInfo()
        {
            if (!viewModel.HasGuild)
            {
                return;
            }
            CoGuild guild = viewModel.Guild;
            int level = viewModel.GuildLevel;

            SetText(gname, guild.Name);
            SetText(glevel, string.Format(L("Loc_Guild_LevelFmt", "Lv.{0}"), level));
            SetText(gmaster, MasterName());

            // Exp is deferred (level 1, exp 0) — the bar reads near-empty, kept so re-adding an exp
            // source needs no layout change. Fill = exp / next-level threshold.
            long exp = guild.Exp;
            CmsGuildLevelRow next = cms.GetGuildLevel(level + 1);
            if (next != null && next.RequiredTotalExp > 0)
            {
                long expMax = next.RequiredTotalExp;
                SetText(expValue, string.Format("{0} / {1}",
                    NumberFormatter.FormatThousands(exp), NumberFormatter.FormatThousands(expMax)));
                float pct = Mathf.Clamp01(expMax > 0 ? (float)exp / expMax : 0f) * 100f;
                if (expFill != null)
                {
                    expFill.style.width = Length.Percent(pct);
                }
            }
            else
            {
                SetText(expValue, L("Loc_Guild_MaxLevel", "MAX"));
                if (expFill != null)
                {
                    expFill.style.width = Length.Percent(100f);
                }
            }

            SetText(statMembersValue, string.Format("{0} / {1}", guild.MemberCount, viewModel.MemberCap));
            SetText(statSlotsValue, string.Format("{0} / {1}", viewModel.Vault.Count, viewModel.StorageCap));
            SetText(statLevelValue, string.Format(L("Loc_Guild_LevelFmt", "Lv.{0}"), level));
            SetText(statPolicyValue, PolicyLabel(guild.JoinPolicy));

            SetText(noticeText, string.IsNullOrEmpty(guild.Notice)
                ? L("Loc_Guild_Notice_Empty", "등록된 공지가 없습니다.")
                : guild.Notice);

            SetText(permRole, string.Format(
                L("Loc_Guild_Perm_Role", "내 권한 · {0}"), RoleLabel(viewModel.ViewerRole)));

            bool manager = viewModel.IsManager;
            bool master = viewModel.IsMaster;
            SetHidden(emblemEdit, !manager);
            SetHidden(noticeEdit, !manager);
            // The master cannot leave (must transfer or disband); a non-master cannot disband.
            SetHidden(leaveButton, master);
            SetHidden(disbandButton, !master);

            LoadEmblemAsync(guild.EmblemNo).Forget();
        }

        // The master's display name, read from the member set (the master is always present).
        private string MasterName()
        {
            IReadOnlyList<GuildMember> members = viewModel.Members;
            for (int i = 0; i < members.Count; i++)
            {
                if (members[i].Role == EGuildRole.Master)
                {
                    return members[i].Name ?? string.Empty;
                }
            }
            return string.Empty;
        }

        private async UniTaskVoid LoadEmblemAsync(int emblemNo)
        {
            ReplaceCts(ref emblemIconCts);
            CancellationToken ct = emblemIconCts.Token;
            CmsGuildEmblemRow row = cms.GetGuildEmblem(emblemNo);
            if (emblem == null || row == null || string.IsNullOrEmpty(row.Image))
            {
                return;
            }
            try
            {
                // Missing emblem art resolves to the shared FallbackSprite via the icon service.
                Texture2D tex = await iconService.LoadIconAsync(row.Image, ct);
                if (tex == null || ct.IsCancellationRequested)
                {
                    return;
                }
                emblem.style.backgroundImage = new StyleBackground(tex);
            }
            catch (OperationCanceledException)
            {
            }
        }

        // ───────────────────── Members panel ─────────────────────

        private void RenderMembers()
        {
            if (membersList == null)
            {
                return;
            }
            membersList.Clear();
            IReadOnlyList<GuildMember> members = viewModel.Members;
            SetHidden(membersEmpty, members.Count != 0);
            SetText(membersCount, string.Format(
                L("Loc_Guild_MembersFmt", "길드원 {0}/{1}"), members.Count, viewModel.MemberCap));

            bool manager = viewModel.IsManager;
            long selfId = viewModel.SelfUserId.Value;

            for (int i = 0; i < members.Count; i++)
            {
                GuildMember m = members[i];
                var row = new VisualElement();
                row.AddToClassList("guild-hud__row");

                row.Add(BuildAvatar(m.Name));

                var name = new Label(m.Name ?? string.Empty);
                name.AddToClassList("guild-hud__cell");
                name.AddToClassList("guild-hud__cell--name");
                row.Add(name);

                var role = new Label(RoleLabel(m.Role));
                role.AddToClassList("guild-hud__role-chip");
                role.AddToClassList(RoleChipModifier(m.Role));
                role.style.width = 120f;
                row.Add(role);

                var level = new Label(string.Format(L("Loc_Guild_LevelFmt", "Lv.{0}"), m.Level));
                level.AddToClassList("guild-hud__cell");
                level.AddToClassList("guild-hud__cell--mono");
                level.style.width = 110f;
                row.Add(level);

                var contrib = new Label(NumberFormatter.FormatThousands(m.Contribution));
                contrib.AddToClassList("guild-hud__cell");
                contrib.AddToClassList("guild-hud__cell--mono");
                contrib.style.width = 120f;
                row.Add(contrib);

                var join = new Label(FormatDate(m.JoinedUnixSec));
                join.AddToClassList("guild-hud__cell");
                join.AddToClassList("guild-hud__cell--dim");
                join.style.width = 140f;
                row.Add(join);

                // Trailing action column, reserved on EVERY row at the same fixed 60px as the header's
                // trailing reserve (guild-hud__col-head) so the data columns stay column-aligned
                // whether or not the manage button is present. The shared guild-hud__row-btn class
                // carries margin-left: 8px (it separates the applicants tab's twin approve/reject
                // buttons); clearing it here keeps this single button's footprint exactly 60px, so a
                // member row's columns don't shift when the manage button appears.
                if (manager && m.Role != EGuildRole.Master && m.UserId.Value != selfId)
                {
                    var manage = new Button { text = L("Loc_Guild_Manage", "관리") };
                    manage.AddToClassList("guild-hud__row-btn");
                    manage.style.width = 60f;
                    manage.style.marginLeft = 0f;
                    GuildMember captured = m;
                    manage.clicked += () => OpenManageModal(captured);
                    row.Add(manage);
                }
                else
                {
                    var spacer = new VisualElement();
                    spacer.style.width = 60f;
                    row.Add(spacer);
                }

                membersList.Add(row);
            }
        }

        // A circular avatar holding the member's initial (no art needed; matches the design).
        private VisualElement BuildAvatar(string name)
        {
            var av = new VisualElement();
            av.AddToClassList("guild-hud__avatar");
            var label = new Label(Initials(name));
            label.AddToClassList("guild-hud__avatar-label");
            label.pickingMode = PickingMode.Ignore;
            av.Add(label);
            return av;
        }

        private static string Initials(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "?";
            }
            // First character — works for a Korean syllable or a Latin initial.
            return name.Substring(0, 1).ToUpperInvariant();
        }

        private static string RoleChipModifier(EGuildRole role)
        {
            switch (role)
            {
                case EGuildRole.Master: return "guild-hud__role-chip--master";
                case EGuildRole.Vice: return "guild-hud__role-chip--vice";
                default: return "guild-hud__role-chip--member";
            }
        }

        // ───────────────────── Vault panel (2-column) ─────────────────────

        private void RenderVault()
        {
            if (vaultGuildGrid == null || vaultMineGrid == null)
            {
                return;
            }
            // A rebuild detaches the old cells; dismiss any open tooltip so no orphaned card lingers.
            ItemTooltip.Hide();
            ReplaceCts(ref vaultIconCts);
            CancellationToken ct = vaultIconCts.Token;

            // Guild storage (a cell → withdraw). Fill with items, then empty slots up to the cap.
            vaultGuildGrid.Clear();
            IReadOnlyList<GuildItem> items = viewModel.Vault;
            int cap = viewModel.StorageCap;
            SetText(vaultGuildCount, string.Format(L("Loc_Guild_VaultCountFmt", "{0}/{1}"), items.Count, cap));
            for (int i = 0; i < items.Count; i++)
            {
                GuildItem gi = items[i];
                vaultGuildGrid.Add(BuildVaultCell(gi.ItemNo, gi.Amount, fromMine: false, ct));
            }
            for (int i = items.Count; i < cap; i++)
            {
                var slot = new VisualElement();
                slot.AddToClassList("guild-hud__vault-cell");
                slot.AddToClassList("guild-hud__vault-cell--empty");
                vaultGuildGrid.Add(slot);
            }

            // My inventory (a cell → deposit). Depositable = stackable goods (VM filters).
            vaultMineGrid.Clear();
            IReadOnlyList<Item> mine = viewModel.DepositableItems;
            SetText(vaultMineCount, mine.Count.ToString());
            for (int i = 0; i < mine.Count; i++)
            {
                Item it = mine[i];
                vaultMineGrid.Add(BuildVaultCell(it.No, it.Amount, fromMine: true, ct));
            }
        }

        // A vault item cell: a graded ItemIconView + a click-anchored tooltip carrying an "이동"
        // action, and a cross-column drag gesture — both route into BeginMove (the quantity popup),
        // exactly like the storage popup's 하역/선적 except the single action is 이동. fromMine selects
        // the direction: my-inventory cell → deposit, guild-storage cell → withdraw.
        private VisualElement BuildVaultCell(ItemNo itemNo, long amount, bool fromMine, CancellationToken ct)
        {
            CmsItemRow row = cms.GetItem(itemNo);
            EItemGrade grade = row != null ? row.ItemGrade : EItemGrade.Common;
            string iconAddress = row != null ? row.Image : null;

            // A plain VisualElement (not a Button): a Button's Clickable captures the pointer on
            // press, which would block the grid's drag-to-scroll and the move drag.
            var cell = new VisualElement();
            cell.AddToClassList("guild-hud__vault-cell");

            var icon = new ItemIconView();
            icon.AddToClassList("item-icon--tile");
            icon.AddToClassList("guild-hud__vault-cell-icon");
            icon.Bind(null, grade, amount, 0, showQuantity: true, compact: true);
            // Pressing the icon shows the shared tooltip (ClickEvent doesn't capture the pointer, so
            // drag-to-scroll + the move drag still work). The 이동 button opens the quantity popup.
            icon.EnableTooltip(
                row != null ? row.Name : string.Empty,
                row != null ? CmsEx.GetLocalizedEnumText(nameof(EInventoryCategory), (int)row.InventoryCategory) : string.Empty,
                ResolveItemDescription(row),
                L("Loc_Guild_Vault_Move", "이동"),
                () => BeginMove(itemNo, fromMine));
            cell.Add(icon);

            RegisterVaultCellDrag(cell, itemNo, amount, grade, iconAddress, fromMine);

            if (!string.IsNullOrEmpty(iconAddress))
            {
                LoadIconAsync(icon, iconAddress, grade, amount, true, ct).Forget();
            }
            return cell;
        }

        private static string ResolveItemDescription(CmsItemRow row)
        {
            if (row == null)
            {
                return string.Empty;
            }
            if (!string.IsNullOrEmpty(row.TooltipDescriptionTextSource))
            {
                return row.TooltipDescriptionText;
            }
            if (!string.IsNullOrEmpty(row.DescriptionTextSource))
            {
                return row.DescriptionText;
            }
            return string.Empty;
        }

        // ── Vault move (deposit / withdraw via the shared quantity popup) ──

        // Open the shared quantity popup for a move: my-inventory → deposit, guild-storage → withdraw.
        // Max is the depositable/withdrawable amount from the VM; a 0 max means nothing can move (no
        // free slot / empty stock) — toast and abort rather than show an empty popup. On confirm the
        // popup fires OnConfirm → ExecuteMove and closes itself. No Capacity section: the guild vault
        // cap is SLOT-based (distinct items), not amount-based, so the amount-capacity preview doesn't
        // apply — the deposit backend stays authoritative on the slot cap.
        private void BeginMove(ItemNo itemNo, bool fromMine)
        {
            long max = fromMine ? viewModel.MaxDeposit(itemNo) : viewModel.MaxWithdraw(itemNo);
            if (max <= 0)
            {
                ToastMsg.Show(L("Loc_Guild_Vault_CantMove", "옮길 수 없습니다"));
                return;
            }
            int maxInt = max > int.MaxValue ? int.MaxValue : (int)max;
            itemQuantityPopupFactory.Open(new ItemQuantityPopupParams
            {
                Sections = ItemQuantityPopupSections.Quantity | ItemQuantityPopupSections.Buttons,
                Max = maxInt,
                ConfirmKey = "Loc_Guild_Vault_Move",
                ConfirmFallback = "이동",
                CancelKey = "Loc_Guild_Cancel",
                CancelFallback = "취소",
                OnConfirm = count => ExecuteMove(itemNo, fromMine, count),
            });
        }

        private void ExecuteMove(ItemNo itemNo, bool fromMine, int count)
        {
            if (count <= 0)
            {
                return;
            }
            // The quantity popup closes itself on confirm; the grids repaint via the VM's
            // VaultChanged / inventory-changed events after the move applies (no optimistic UI).
            if (fromMine)
            {
                viewModel.DepositAsync(itemNo, count).Forget();
            }
            else
            {
                viewModel.WithdrawAsync(itemNo, count).Forget();
            }
        }

        // ── Vault drag-to-move (guild storage ↔ my inventory) ──

        // Attach a pointer-drag gesture to one vault cell (mirrors StoragePopupView.RegisterGoodsCellDrag).
        // Mouse/pen arms once the pointer travels past MoveDragThreshold (8px); touch arms on a ~0.3s
        // long-press that has not moved past the threshold (a horizontal swipe past it arms immediately;
        // a vertical swipe cancels the long-press and falls through to the grid's elastic scroll). Once
        // armed we capture the pointer, spawn the follow-the-pointer ghost, and StopPropagation so the
        // grid does not also scroll under the move. On release over the OPPOSITE column, BeginMove opens
        // the quantity popup. All callbacks register at TrickleDown so the cell sees the pointer first.
        private void RegisterVaultCellDrag(
            VisualElement cell, ItemNo itemNo, long amount, EItemGrade grade, string iconAddress, bool fromMine)
        {
            Vector2 pointerStart = Vector2.zero;
            bool tracking = false;
            bool armed = false;
            int activePointerId = -1;
            bool isTouch = false;
            Vector2 lastTouchPos = Vector2.zero;
            IVisualElementScheduledItem longPressItem = null;

            cell.RegisterCallback<PointerDownEvent>(e =>
            {
                pointerStart = e.position;
                lastTouchPos = e.position;
                activePointerId = e.pointerId;
                tracking = true;
                armed = false;
                isTouch = e.pointerType == UnityEngine.UIElements.PointerType.touch;

                if (isTouch)
                {
                    longPressItem = cell.schedule.Execute(() =>
                    {
                        activeLongPress = null;
                        if (!tracking || armed)
                        {
                            return;
                        }
                        if ((lastTouchPos - pointerStart).magnitude > MoveDragThreshold)
                        {
                            return;
                        }
                        armed = true;
                        cell.CapturePointer(activePointerId);
                        SpawnGhost(itemNo, amount, grade, iconAddress, lastTouchPos);
                    }).StartingIn(TouchLongPressMs);
                    activeLongPress = longPressItem;
                }
            }, TrickleDown.TrickleDown);

            cell.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!tracking || e.pointerId != activePointerId)
                {
                    return;
                }

                if (isTouch)
                {
                    lastTouchPos = e.position;
                    if (!armed)
                    {
                        // Grids scroll vertically; the cross-column move is horizontal. A horizontal
                        // swipe past the threshold arms the move now; a vertical swipe cancels the
                        // long-press and falls through to the native elastic scroll.
                        Vector2 d = (Vector2)e.position - pointerStart;
                        float adx = Mathf.Abs(d.x);
                        float ady = Mathf.Abs(d.y);
                        if (adx > MoveDragThreshold && adx >= ady)
                        {
                            CancelLocalLongPress(ref longPressItem);
                            armed = true;
                            cell.CapturePointer(activePointerId);
                            SpawnGhost(itemNo, amount, grade, iconAddress, e.position);
                            MoveGhost(e.position);
                            e.StopPropagation();
                            return;
                        }
                        if (ady > MoveDragThreshold)
                        {
                            CancelLocalLongPress(ref longPressItem);
                        }
                        return;
                    }
                    MoveGhost(e.position);
                    e.StopPropagation();
                    return;
                }

                // Mouse/pen: a move drag requires the left button physically held. A stale hover
                // (e.g. after a press was spent dismissing a tooltip) must never arm a phantom drag.
                if ((e.pressedButtons & 1) == 0)
                {
                    if (armed)
                    {
                        RemoveGhost();
                    }
                    if (cell.HasPointerCapture(e.pointerId))
                    {
                        cell.ReleasePointer(e.pointerId);
                    }
                    tracking = false;
                    armed = false;
                    activePointerId = -1;
                    return;
                }
                if (!armed)
                {
                    float dist = (e.position - (Vector3)pointerStart).magnitude;
                    if (dist <= MoveDragThreshold)
                    {
                        return;
                    }
                    armed = true;
                    cell.CapturePointer(e.pointerId);
                    SpawnGhost(itemNo, amount, grade, iconAddress, e.position);
                }
                MoveGhost(e.position);
                e.StopPropagation();
            }, TrickleDown.TrickleDown);

            cell.RegisterCallback<PointerUpEvent>(e =>
            {
                RemoveGhost();
                CancelLocalLongPress(ref longPressItem);

                bool wasArmed = armed;
                if (cell.HasPointerCapture(e.pointerId))
                {
                    cell.ReleasePointer(e.pointerId);
                }
                if (e.pointerId == activePointerId)
                {
                    tracking = false;
                    armed = false;
                    activePointerId = -1;
                }
                if (!wasArmed)
                {
                    return;
                }
                e.StopPropagation();
                if (DroppedOnOppositeColumn(e.position, fromMine))
                {
                    BeginMove(itemNo, fromMine);
                }
            }, TrickleDown.TrickleDown);

            cell.RegisterCallback<PointerCancelEvent>(e =>
            {
                RemoveGhost();
                CancelLocalLongPress(ref longPressItem);
                if (cell.HasPointerCapture(e.pointerId))
                {
                    cell.ReleasePointer(e.pointerId);
                }
                if (e.pointerId == activePointerId)
                {
                    tracking = false;
                    armed = false;
                    activePointerId = -1;
                }
            }, TrickleDown.TrickleDown);
        }

        private void CancelLocalLongPress(ref IVisualElementScheduledItem longPressItem)
        {
            if (longPressItem != null)
            {
                longPressItem.Pause();
                if (ReferenceEquals(activeLongPress, longPressItem))
                {
                    activeLongPress = null;
                }
                longPressItem = null;
            }
        }

        private void CancelLongPress()
        {
            activeLongPress?.Pause();
            activeLongPress = null;
        }

        // Spawn the translucent follow-the-pointer ghost (a clone of the dragged cell's icon). A
        // DIRECT child of root so a grid ScrollView's overflow:hidden never clips it as it crosses the
        // column boundary. Non-interactive (picking Ignore) so it can't eat a pointer event mid-drag.
        private void SpawnGhost(ItemNo itemNo, long amount, EItemGrade grade, string iconAddress, Vector2 panelPos)
        {
            RemoveGhost();

            var ghost = new VisualElement { name = "guild-hud__vault-drag-ghost" };
            ghost.pickingMode = PickingMode.Ignore;
            ghost.style.position = Position.Absolute;
            float ghostSize = VaultCellSize * 1.08f;
            ghost.style.width = ghostSize;
            ghost.style.height = ghostSize;
            ghost.style.opacity = 0.85f;
            dragGhostHalf = ghostSize * 0.5f;

            var icon = new ItemIconView { pickingMode = PickingMode.Ignore };
            icon.AddToClassList("guild-hud__vault-cell-icon");
            icon.Bind(null, grade, amount, 0, showQuantity: true, compact: true);
            ghost.Add(icon);

            root.Add(ghost);
            ghost.BringToFront();
            dragGhost = ghost;
            MoveGhost(panelPos);

            LoadGhostIconAsync(ghost, icon, iconAddress, grade, amount).Forget();
        }

        private async UniTaskVoid LoadGhostIconAsync(
            VisualElement ghost, ItemIconView icon, string iconAddress, EItemGrade grade, long amount)
        {
            if (string.IsNullOrEmpty(iconAddress))
            {
                return;
            }
            try
            {
                Texture2D tex = await iconService.LoadIconAsync(iconAddress, this.GetCancellationTokenOnDestroy());
                if (tex == null || dragGhost != ghost)
                {
                    return;
                }
                icon.Bind(tex, grade, amount, 0, showQuantity: true, compact: true);
            }
            catch (OperationCanceledException)
            {
            }
        }

        // Center the ghost on the pointer. Uses the cached half-extent (not resolvedStyle.width, NaN
        // on the spawn frame) so the first placement is already centered (no top-left flash).
        private void MoveGhost(Vector2 panelPos)
        {
            if (dragGhost == null)
            {
                return;
            }
            Vector2 origin = root.worldBound.position;
            dragGhost.style.left = panelPos.x - origin.x - dragGhostHalf;
            dragGhost.style.top = panelPos.y - origin.y - dragGhostHalf;
        }

        private void RemoveGhost()
        {
            dragGhost?.RemoveFromHierarchy();
            dragGhost = null;
        }

        // True when the release is over the OPPOSITE column: a my-inventory cell must drop on the
        // guild-storage column (deposit), a guild-storage cell on the my-inventory column (withdraw).
        private bool DroppedOnOppositeColumn(Vector2 panelPosition, bool fromMine)
        {
            VisualElement target = fromMine ? vaultGuildCol : vaultMineCol;
            if (target == null)
            {
                return false;
            }
            return target.worldBound.Contains(panelPosition);
        }

        // ───────────────────── Applicants panel ─────────────────────

        private void RenderApplicants()
        {
            UpdateApplicantsBadge();
            if (applicantsList == null)
            {
                return;
            }
            applicantsList.Clear();
            IReadOnlyList<GuildApplicant> applicants = viewModel.Applicants;
            SetHidden(applicantsEmpty, applicants.Count != 0);
            SetText(applicantsCount, string.Format(
                L("Loc_Guild_PendingFmt", "{0}건 대기"), applicants.Count));

            for (int i = 0; i < applicants.Count; i++)
            {
                GuildApplicant a = applicants[i];
                var row = new VisualElement();
                row.AddToClassList("guild-hud__row");

                row.Add(BuildAvatar(a.Name));

                var col = new VisualElement();
                col.AddToClassList("guild-hud__applicant-col");
                var name = new Label(a.Name ?? string.Empty);
                name.AddToClassList("guild-hud__applicant-name");
                col.Add(name);
                var meta = new Label(string.Format(
                    L("Loc_Guild_ApplicantMetaFmt", "Lv.{0} · {1}"), a.Level, FormatDate(a.AppliedUnixSec)));
                meta.AddToClassList("guild-hud__applicant-meta");
                col.Add(meta);
                row.Add(col);

                var msg = new Label(string.IsNullOrEmpty(a.Message)
                    ? L("Loc_Guild_Applicant_NoMsg", "(가입 메시지 없음)")
                    : a.Message);
                msg.AddToClassList("guild-hud__applicant-msg");
                row.Add(msg);

                var approve = new Button { text = L("Loc_Guild_Approve", "수락") };
                approve.AddToClassList("guild-hud__row-btn");
                approve.AddToClassList("guild-hud__row-btn--accept");
                UserId approveId = a.UserId;
                approve.clicked += () => viewModel.ApproveAsync(approveId).Forget();
                row.Add(approve);

                var reject = new Button { text = L("Loc_Guild_Reject", "거절") };
                reject.AddToClassList("guild-hud__row-btn");
                UserId rejectId = a.UserId;
                reject.clicked += () => viewModel.RejectAsync(rejectId).Forget();
                row.Add(reject);

                applicantsList.Add(row);
            }
        }

        private void UpdateApplicantsBadge()
        {
            if (tabApplicantsBadge == null)
            {
                return;
            }
            int count = viewModel.Applicants.Count;
            SetHidden(tabApplicantsBadge, count <= 0);
            tabApplicantsBadge.text = count.ToString();
        }

        // ───────────────────── Notices panel ─────────────────────

        private void RenderNotices()
        {
            if (noticesList == null)
            {
                return;
            }
            noticesList.Clear();
            IReadOnlyList<GuildNotice> notices = viewModel.Notices;
            SetHidden(noticesEmpty, notices.Count != 0);

            for (int i = 0; i < notices.Count; i++)
            {
                GuildNotice n = notices[i];
                var row = new VisualElement();
                row.AddToClassList("guild-hud__notice-row");
                if (n.Unread)
                {
                    row.AddToClassList("guild-hud__notice-row--unread");
                }

                var icon = new VisualElement();
                icon.AddToClassList("guild-hud__notice-icon");
                row.Add(icon);

                var text = new Label(NoticeText(n));
                text.AddToClassList("guild-hud__notice-line");
                row.Add(text);

                var time = new Label(FormatDate(n.CreatedUnixSec));
                time.AddToClassList("guild-hud__notice-time");
                row.Add(time);

                noticesList.Add(row);
            }
        }

        private string NoticeText(GuildNotice n)
        {
            string actor = string.IsNullOrEmpty(n.ActorName)
                ? L("Loc_Guild_SomeMember", "누군가")
                : n.ActorName;
            switch (n.Kind)
            {
                case EGuildNoticeKind.Application:
                    return string.Format(L("Loc_Guild_Notice_Application", "{0}님이 가입을 신청했습니다"), actor);
                case EGuildNoticeKind.Approved:
                    return string.Format(L("Loc_Guild_Notice_Approved", "{0}님의 가입이 승인되었습니다"), actor);
                case EGuildNoticeKind.Rejected:
                    return string.Format(L("Loc_Guild_Notice_Rejected", "{0}님의 가입이 거절되었습니다"), actor);
                case EGuildNoticeKind.Kicked:
                    return string.Format(L("Loc_Guild_Notice_Kicked", "{0}님이 추방되었습니다"), actor);
                case EGuildNoticeKind.RoleChanged:
                    return string.Format(L("Loc_Guild_Notice_RoleChanged", "{0}님의 직책이 변경되었습니다"), actor);
                default:
                    return actor;
            }
        }

        // ───────────────────── Info actions ─────────────────────

        private void OnLeaveClicked()
        {
            confirmPopupFactory.Open(
                L("Loc_Guild_LeaveConfirm", "정말 이 길드에서 탈퇴하시겠습니까?"),
                onConfirm: () => viewModel.LeaveAsync().Forget(),
                confirmText: L("Loc_Guild_Leave", "길드 탈퇴"),
                cancelText: L("Loc_Guild_Cancel", "취소"));
        }

        private void OnDisbandClicked()
        {
            // Disband destroys the guild irreversibly — always gate it behind the shared confirm.
            confirmPopupFactory.Open(
                L("Loc_Guild_DisbandConfirm", "길드를 해산하면 되돌릴 수 없습니다. 정말 해산하시겠습니까?"),
                onConfirm: () => viewModel.DisbandAsync().Forget(),
                confirmText: L("Loc_Guild_Disband", "길드 해산"),
                cancelText: L("Loc_Guild_Cancel", "취소"));
        }

        // ───────────────────── Notice modal ─────────────────────

        private void OpenNoticeModal()
        {
            if (nmInput != null)
            {
                nmInput.SetValueWithoutNotify(viewModel.HasGuild ? viewModel.Guild.Notice ?? string.Empty : string.Empty);
            }
            SetHidden(noticeModal, false);
        }

        private void OnNoticeConfirmClicked()
        {
            string notice = nmInput != null ? nmInput.value : string.Empty;
            SetNoticeAsync(notice).Forget();
        }

        private async UniTaskVoid SetNoticeAsync(string notice)
        {
            await viewModel.SetNoticeAsync(notice);
            CloseAllModals();
        }

        // ───────────────────── Emblem modal ─────────────────────

        private void OpenEmblemModal()
        {
            RebuildEmblemGrid();
            SetHidden(emblemModal, false);
        }

        private void RebuildEmblemGrid()
        {
            if (emGrid == null)
            {
                return;
            }
            ReplaceCts(ref emGridIconCts);
            CancellationToken ct = emGridIconCts.Token;

            emGrid.Clear();
            foreach (CmsGuildEmblemRow row in cms.GetAllGuildEmblemRows())
            {
                if (row == null)
                {
                    continue;
                }
                var tile = new VisualElement();
                tile.AddToClassList("guild-hud__em-tile");
                int emblemNo = row.No;
                if (viewModel.HasGuild && viewModel.Guild.EmblemNo == emblemNo)
                {
                    tile.AddToClassList("guild-hud__em-tile--active");
                }
                tile.RegisterCallback<ClickEvent>(_ => OnEmblemPicked(emblemNo));
                emGrid.Add(tile);

                if (!string.IsNullOrEmpty(row.Image))
                {
                    LoadEmblemTileAsync(tile, row.Image, ct).Forget();
                }
            }
        }

        private async UniTaskVoid LoadEmblemTileAsync(VisualElement tile, string address, CancellationToken ct)
        {
            try
            {
                Texture2D tex = await iconService.LoadIconAsync(address, ct);
                if (tex == null || ct.IsCancellationRequested)
                {
                    return;
                }
                tile.style.backgroundImage = new StyleBackground(tex);
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void OnEmblemPicked(int emblemNo)
        {
            EmblemPickAsync(emblemNo).Forget();
        }

        private async UniTaskVoid EmblemPickAsync(int emblemNo)
        {
            await viewModel.SetEmblemAsync(emblemNo);
            CloseAllModals();
        }

        // ───────────────────── Member-manage modal ─────────────────────

        private void OpenManageModal(GuildMember member)
        {
            manageTarget = member.UserId;
            manageTargetRole = member.Role;
            SetText(mmName, member.Name ?? string.Empty);

            bool master = viewModel.IsMaster;
            bool targetVice = member.Role == EGuildRole.Vice;
            // Master-only powers; kick is available to any manager against a non-master.
            SetHidden(mmAppointVice, !(master && !targetVice));
            SetHidden(mmRemoveVice, !(master && targetVice));
            SetHidden(mmTransfer, !master);
            SetHidden(mmKick, false);

            SetHidden(manageModal, false);
        }

        // Runs a manage mutation (already a UniTask from the VM) then closes the modal.
        private void RunManageAction(UniTask action)
        {
            RunManageActionAsync(action).Forget();
        }

        private async UniTaskVoid RunManageActionAsync(UniTask action)
        {
            await action;
            CloseAllModals();
        }

        // ───────────────────── Modal helpers ─────────────────────

        private bool IsAnyModalOpen()
        {
            return IsModalOpen(emblemModal)
                || IsModalOpen(noticeModal) || IsModalOpen(manageModal);
        }

        private static bool IsModalOpen(VisualElement modal)
        {
            return modal != null && !modal.ClassListContains("hidden");
        }

        private void CloseAllModals()
        {
            SetHidden(emblemModal, true);
            SetHidden(noticeModal, true);
            SetHidden(manageModal, true);
        }

        // ───────────────────── Localized value helpers ─────────────────────

        private string PolicyLabel(EGuildJoinPolicy policy)
        {
            return policy == EGuildJoinPolicy.Auto
                ? L("Loc_Guild_Policy_Auto", "자유 가입")
                : L("Loc_Guild_Policy_Approval", "승인 가입");
        }

        private string RoleLabel(EGuildRole role)
        {
            switch (role)
            {
                case EGuildRole.Master: return L("Loc_Guild_Role_Master", "길드장");
                case EGuildRole.Vice: return L("Loc_Guild_Role_Vice", "부길드장");
                default: return L("Loc_Guild_Role_Member", "길드원");
            }
        }

        // ───────────────────── Shared helpers ─────────────────────

        private async UniTaskVoid LoadIconAsync(
            ItemIconView icon, string address, EItemGrade grade, long qty, bool showQty, CancellationToken ct)
        {
            try
            {
                Texture2D tex = await iconService.LoadIconAsync(address, ct);
                if (tex == null || ct.IsCancellationRequested)
                {
                    return;
                }
                icon.Bind(tex, grade, qty, 0, showQuantity: showQty, compact: showQty);
            }
            catch (OperationCanceledException)
            {
            }
        }

        private static string FormatDate(long unixSec)
        {
            if (unixSec <= 0)
            {
                return string.Empty;
            }
            DateTimeOffset dt = DateTimeOffset.FromUnixTimeSeconds(unixSec).ToLocalTime();
            return $"{dt.Month:00}.{dt.Day:00} {dt.Hour:00}:{dt.Minute:00}";
        }

        private string L(string key, string fallback) => CmsLocalization.Get(LocTable, key, fallback);

        private static void SetText(TextElement element, string text)
        {
            if (element != null)
            {
                element.text = text;
            }
        }

        private void SetTabText(Button tab, string key, string fallback)
        {
            if (tab == null)
            {
                return;
            }
            var label = tab.Q<Label>(className: "guild-hud__tab-label");
            SetText(label, L(key, fallback));
        }

        private static void SetHidden(VisualElement element, bool hidden)
        {
            if (element == null)
            {
                return;
            }
            element.EnableInClassList("hidden", hidden);
        }

        private static void ReplaceCts(ref CancellationTokenSource cts)
        {
            cts?.Cancel();
            cts?.Dispose();
            cts = new CancellationTokenSource();
        }

        private void CancelIconLoads()
        {
            vaultIconCts?.Cancel();
            vaultIconCts?.Dispose();
            emblemIconCts?.Cancel();
            emblemIconCts?.Dispose();
            emGridIconCts?.Cancel();
            emGridIconCts?.Dispose();
        }
    }
}
