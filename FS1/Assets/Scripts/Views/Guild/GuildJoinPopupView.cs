using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core;
using FS1.Core.Assets;
using FS1.Core.Popup;
using FS1.Core.Toast;
using FS1.Core.UI;
using FS1.Models.Application;
using FS1.ViewModels.Guild;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;
using CoGuild = FS1.Network.Guild;

namespace FS1.Views.Guild
{
    /// <summary>
    /// 길드 가입 안내 popup — shown when the player taps the guild button while NOT in a guild
    /// (a PopupView, not the guild HUD). Two internal views switched by state: search (the landing
    /// view — browse + join, with a 길드 창설 button and a refresh button in its head) and create
    /// (emblem + name + policy + cost). Based on reference/claude_design/guild/project/길드 가입 안내.dc.html.
    ///
    /// All backend logic lives in <see cref="GuildJoinPopupViewModel"/> (store-less); this View only
    /// queries elements, paints, and forwards clicks. SF-3: the localbackend search returns empty, so
    /// the design's empty-state renders; create is fully REAL (atomic create-with-emblem). Missing
    /// design art (emblems, stickers) resolves to the shared FallbackSprite via the icon service.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class GuildJoinPopupView : PopupViewBase
    {
        private const string LocTable = "CommonUI";
        private const int SearchDebounceMs = 300;

        private enum JoinView
        {
            Search,
            Create,
        }

        private GuildJoinPopupViewModel viewModel;
        private IItemIconService iconService;
        // To jump straight to the guild HUD after a successful auto-join / create (close popup → HUD).
        private IGuildHudService guildHudService;

        private JoinView activeView = JoinView.Search;
        // The design's create form defaults to 승인 가입 (approval) + the first emblem.
        private EGuildJoinPolicy createPolicy = EGuildJoinPolicy.Approval;
        private int selectedEmblem = 1;

        // ── View cards ──
        private VisualElement searchCard;
        private VisualElement createCard;

        // ── Search (the landing view) ──
        private Label searchTitle;
        private Button searchRefresh;
        private Button searchCreate;
        private Button searchClose;
        private TextField searchInput;
        private Label searchPlaceholder;
        private ScrollView searchList;
        private Label searchEmpty;

        // ── Create ──
        private Button createBack;
        private Label createTitle;
        private Button createClose;
        private Label ccEmblemLabel;
        private VisualElement ccEmblemGrid;
        private Label ccNameLabel;
        private TextField ccName;
        private Label ccNameHint;
        private Label ccPolicyLabel;
        private Button ccPolicyApproval;
        private Label ccPolicyApprovalTitle;
        private Label ccPolicyApprovalDesc;
        private Button ccPolicyAuto;
        private Label ccPolicyAutoTitle;
        private Label ccPolicyAutoDesc;
        private Label ccCostLabel;
        private Label ccCostValue;
        private Button ccCancel;
        private Button ccSubmit;

        // Per-rebuild icon-load cancellation so a stale texture never binds to a recycled emblem tile.
        private CancellationTokenSource emblemIconCts;
        private CancellationTokenSource searchDebounceCts;

        [Inject]
        public void Construct(
            GuildJoinPopupViewModel viewModel, IItemIconService iconService, IGuildHudService guildHudService)
        {
            this.viewModel = viewModel;
            this.iconService = iconService;
            this.guildHudService = guildHudService;
        }

        // ───────────────────── PopupViewBase hooks ─────────────────────

        protected override void OnFirstOpen()
        {
            QueryElements();
            WireEvents();
            SetupScrolls();
            viewModel.BrowseChanged += RenderBrowse;
            viewModel.Toast += OnToast;
            RefreshLocale();
        }

        protected override void OnPopupOpened()
        {
            // Every open starts on the search landing view.
            SetView(JoinView.Search);
        }

        protected override void OnLocaleChanged()
        {
            RefreshLocale();
            RenderActiveView();
        }

        protected override void OnDestroy()
        {
            if (viewModel != null)
            {
                viewModel.BrowseChanged -= RenderBrowse;
                viewModel.Toast -= OnToast;
            }
            CancelIconLoads();
            searchDebounceCts?.Cancel();
            searchDebounceCts?.Dispose();
            base.OnDestroy();
        }

        private void OnToast(string message)
        {
            ToastMsg.Show(message);
        }

        // ───────────────────── Element query + wiring ─────────────────────

        private void QueryElements()
        {
            searchCard = root.Q<VisualElement>("guild-join-popup__search");
            createCard = root.Q<VisualElement>("guild-join-popup__create");

            searchTitle = root.Q<Label>("guild-join-popup__search-title");
            searchRefresh = root.Q<Button>("guild-join-popup__search-refresh");
            searchCreate = root.Q<Button>("guild-join-popup__search-create");
            searchClose = root.Q<Button>("guild-join-popup__search-close");
            searchInput = root.Q<TextField>("guild-join-popup__search-input");
            searchPlaceholder = root.Q<Label>("guild-join-popup__search-placeholder");
            searchList = root.Q<ScrollView>("guild-join-popup__search-list");
            searchEmpty = root.Q<Label>("guild-join-popup__search-empty");

            createBack = root.Q<Button>("guild-join-popup__create-back");
            createTitle = root.Q<Label>("guild-join-popup__create-title");
            createClose = root.Q<Button>("guild-join-popup__create-close");
            ccEmblemLabel = root.Q<Label>("guild-join-popup__cc-emblem-label");
            ccEmblemGrid = root.Q<VisualElement>("guild-join-popup__cc-emblem-grid");
            ccNameLabel = root.Q<Label>("guild-join-popup__cc-name-label");
            ccName = root.Q<TextField>("guild-join-popup__cc-name");
            ccNameHint = root.Q<Label>("guild-join-popup__cc-name-hint");
            ccPolicyLabel = root.Q<Label>("guild-join-popup__cc-policy-label");
            ccPolicyApproval = root.Q<Button>("guild-join-popup__cc-policy-approval");
            ccPolicyApprovalTitle = root.Q<Label>("guild-join-popup__cc-policy-approval-title");
            ccPolicyApprovalDesc = root.Q<Label>("guild-join-popup__cc-policy-approval-desc");
            ccPolicyAuto = root.Q<Button>("guild-join-popup__cc-policy-auto");
            ccPolicyAutoTitle = root.Q<Label>("guild-join-popup__cc-policy-auto-title");
            ccPolicyAutoDesc = root.Q<Label>("guild-join-popup__cc-policy-auto-desc");
            ccCostLabel = root.Q<Label>("guild-join-popup__cc-cost-label");
            ccCostValue = root.Q<Label>("guild-join-popup__cc-cost-value");
            ccCancel = root.Q<Button>("guild-join-popup__cc-cancel");
            ccSubmit = root.Q<Button>("guild-join-popup__cc-submit");
        }

        private void WireEvents()
        {
            if (searchClose != null) searchClose.clicked += RequestClose;
            if (searchCreate != null) searchCreate.clicked += () => SetView(JoinView.Create);
            if (searchRefresh != null) searchRefresh.clicked += OnRefreshClicked;
            if (searchInput != null) searchInput.RegisterValueChangedCallback(OnSearchChanged);

            if (createBack != null) createBack.clicked += () => SetView(JoinView.Search);
            if (createClose != null) createClose.clicked += RequestClose;
            if (ccCancel != null) ccCancel.clicked += () => SetView(JoinView.Search);
            if (ccSubmit != null) ccSubmit.clicked += OnCreateSubmit;
            if (ccPolicyApproval != null) ccPolicyApproval.clicked += () => SetPolicy(EGuildJoinPolicy.Approval);
            if (ccPolicyAuto != null) ccPolicyAuto.clicked += () => SetPolicy(EGuildJoinPolicy.Auto);
        }

        private void SetupScrolls()
        {
            EnableDragScroll(searchList);
            EnableDragScroll(root.Q<ScrollView>("guild-join-popup__cc-emblem-scroll"));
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

        // ───────────────────── Localized static text ─────────────────────

        private void RefreshLocale()
        {
            SetText(searchTitle, L("Loc_GuildJoin_Search_Title", "길드 찾기"));
            SetText(searchCreate, L("Loc_GuildJoin_CreateCard_Title", "길드 창설"));
            SetText(searchPlaceholder, L("Loc_GuildJoin_Search_Placeholder", "길드 이름으로 검색"));
            SetText(searchEmpty, L("Loc_GuildJoin_Search_Empty", "검색 결과가 없습니다. 새 길드를 창설해 보세요."));

            SetText(createTitle, L("Loc_GuildJoin_Create_Title", "새 길드 창설"));
            SetText(ccEmblemLabel, L("Loc_GuildJoin_Emblem", "엠블럼"));
            SetText(ccNameLabel, L("Loc_GuildJoin_Name", "길드 이름"));
            SetText(ccNameHint, L("Loc_GuildJoin_NameHint",
                "서버 전체에서 유일해야 하며, 생성 후에는 마스터만 변경할 수 있습니다."));
            SetText(ccPolicyLabel, L("Loc_GuildJoin_Policy", "가입 정책"));
            SetText(ccPolicyApprovalTitle, L("Loc_GuildJoin_Policy_Approval", "승인 가입"));
            SetText(ccPolicyApprovalDesc, L("Loc_GuildJoin_Policy_Approval_Desc", "신청 후 마스터·부마스터의 승인이 필요합니다."));
            SetText(ccPolicyAutoTitle, L("Loc_GuildJoin_Policy_Auto", "자동 가입"));
            SetText(ccPolicyAutoDesc, L("Loc_GuildJoin_Policy_Auto_Desc", "정원 이내라면 즉시 가입됩니다."));
            SetText(ccCostLabel, L("Loc_GuildJoin_CreateCost", "창설 비용"));
            SetText(ccCostValue, string.Format(
                L("Loc_GuildJoin_CostFmt", "골드 {0}"), NumberFormatter.FormatThousands(GuildCreateCost.Value)));
            SetText(ccCancel, L("Loc_GuildJoin_Cancel", "취소"));
            SetText(ccSubmit, L("Loc_GuildJoin_Create_Confirm", "길드 창설"));
        }

        // ───────────────────── View switching ─────────────────────

        private void SetView(JoinView v)
        {
            activeView = v;
            SetHidden(searchCard, v != JoinView.Search);
            SetHidden(createCard, v != JoinView.Create);
            RenderActiveView();

            switch (v)
            {
                case JoinView.Search:
                    if (searchInput != null)
                    {
                        searchInput.SetValueWithoutNotify(string.Empty);
                    }
                    UpdateSearchPlaceholder();
                    viewModel.SearchAsync(string.Empty).Forget();
                    break;
                case JoinView.Create:
                    ResetCreateForm();
                    break;
                default:
                    break;
            }
        }

        private void RenderActiveView()
        {
            if (activeView == JoinView.Search)
            {
                RenderBrowse();
            }
        }

        // ───────────────────── Search / browse ─────────────────────

        // Manual refresh (head button) — re-run the search with whatever term is currently typed.
        private void OnRefreshClicked()
        {
            string term = searchInput != null ? searchInput.value : string.Empty;
            viewModel.SearchAsync(term).Forget();
        }

        private void OnSearchChanged(ChangeEvent<string> evt)
        {
            UpdateSearchPlaceholder();
            searchDebounceCts?.Cancel();
            searchDebounceCts?.Dispose();
            searchDebounceCts = new CancellationTokenSource();
            DebounceSearchAsync(evt.newValue, searchDebounceCts.Token).Forget();
        }

        private async UniTaskVoid DebounceSearchAsync(string query, CancellationToken ct)
        {
            try
            {
                await UniTask.Delay(SearchDebounceMs, cancellationToken: ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            await viewModel.SearchAsync(query);
        }

        private void UpdateSearchPlaceholder()
        {
            if (searchPlaceholder == null || searchInput == null)
            {
                return;
            }
            SetHidden(searchPlaceholder, !string.IsNullOrEmpty(searchInput.value));
        }

        private void RenderBrowse()
        {
            if (searchList == null)
            {
                return;
            }
            searchList.Clear();
            IReadOnlyList<CoGuild> guilds = viewModel.Browse;
            SetHidden(searchEmpty, guilds.Count != 0);

            for (int i = 0; i < guilds.Count; i++)
            {
                searchList.Add(BuildBrowseRow(guilds[i]));
            }
        }

        // A guild row: name/level + policy + member count + join button. No left emblem thumbnail
        // (the design's per-row image column was dropped).
        private VisualElement BuildBrowseRow(CoGuild g)
        {
            var row = new VisualElement();
            row.AddToClassList("guild-join-popup__row");

            var col = new VisualElement();
            col.AddToClassList("guild-join-popup__row-col");
            int level = viewModel.LevelOf(g.Exp);
            var nameLine = new VisualElement();
            nameLine.AddToClassList("guild-join-popup__row-nameline");
            var name = new Label(g.Name);
            name.AddToClassList("guild-join-popup__row-name");
            nameLine.Add(name);
            var lv = new Label(string.Format(L("Loc_GuildJoin_LvFmt", "Lv.{0}"), level));
            lv.AddToClassList("guild-join-popup__row-lv");
            nameLine.Add(lv);
            col.Add(nameLine);
            var sub = new Label(PolicyLabel(g.JoinPolicy));
            sub.AddToClassList("guild-join-popup__row-sub");
            col.Add(sub);
            row.Add(col);

            int cap = viewModel.MemberCapOf(level);
            var mem = new Label(string.Format(
                L("Loc_GuildJoin_MembersFmt", "길드원 {0}/{1}"), g.MemberCount, cap));
            mem.AddToClassList("guild-join-popup__row-mem");
            row.Add(mem);

            bool isAuto = g.JoinPolicy == EGuildJoinPolicy.Auto;
            bool full = cap > 0 && g.MemberCount >= cap;
            var join = new Button();
            join.AddToClassList("guild-join-popup__row-join");
            if (full)
            {
                join.text = L("Loc_GuildJoin_Full", "정원 초과");
                join.SetEnabled(false);
            }
            else
            {
                join.text = isAuto ? L("Loc_GuildJoin_Join", "가입") : L("Loc_GuildJoin_Apply", "가입 신청");
                join.AddToClassList("guild-join-popup__row-join--gold");
                GuildId gid = g.GuildId;
                join.clicked += () => JoinAsync(gid, isAuto).Forget();
            }
            row.Add(join);

            return row;
        }

        private async UniTaskVoid JoinAsync(GuildId guildId, bool isAuto)
        {
            bool ok = await viewModel.JoinAsync(guildId, isAuto);
            if (!ok)
            {
                return;
            }
            // Close the onboarding popup (the VM already toasted). An AUTO-join makes the player a
            // member immediately → jump straight to the guild HUD; an approval-policy apply only SENDS
            // an application (not yet a member), so it just closes.
            RequestClose();
            if (isAuto)
            {
                guildHudService.OpenHud();
            }
        }

        // ───────────────────── Create form ─────────────────────

        private void ResetCreateForm()
        {
            if (ccName != null)
            {
                ccName.SetValueWithoutNotify(string.Empty);
            }
            selectedEmblem = 1;
            SetPolicy(EGuildJoinPolicy.Approval);
            RebuildEmblemGrid();
        }

        private void SetPolicy(EGuildJoinPolicy policy)
        {
            createPolicy = policy;
            ccPolicyApproval?.EnableInClassList("guild-join-popup__policy-opt--active", policy == EGuildJoinPolicy.Approval);
            ccPolicyAuto?.EnableInClassList("guild-join-popup__policy-opt--active", policy == EGuildJoinPolicy.Auto);
        }

        private void RebuildEmblemGrid()
        {
            if (ccEmblemGrid == null)
            {
                return;
            }
            ReplaceCts(ref emblemIconCts);
            CancellationToken ct = emblemIconCts.Token;

            ccEmblemGrid.Clear();
            foreach (CmsGuildEmblemRow row in viewModel.Emblems)
            {
                if (row == null)
                {
                    continue;
                }
                int emblemNo = row.No;
                var tile = new VisualElement();
                tile.AddToClassList("guild-join-popup__emblem-tile");
                if (emblemNo == selectedEmblem)
                {
                    tile.AddToClassList("guild-join-popup__emblem-tile--active");
                }
                tile.RegisterCallback<ClickEvent>(_ => OnEmblemPicked(emblemNo));
                ccEmblemGrid.Add(tile);
                if (!string.IsNullOrEmpty(row.Image))
                {
                    ApplyBackgroundAsync(tile, row.Image, ct).Forget();
                }
            }
        }

        private void OnEmblemPicked(int emblemNo)
        {
            selectedEmblem = emblemNo;
            // Re-mark the active tile (cheap rebuild; the grid is small).
            RebuildEmblemGrid();
        }

        private void OnCreateSubmit()
        {
            string name = ccName != null ? ccName.value : string.Empty;
            if (string.IsNullOrWhiteSpace(name))
            {
                ToastMsg.Show(L("Loc_GuildJoin_NameRequired", "길드 이름을 입력하세요"));
                return;
            }
            CreateAsync(name, createPolicy, selectedEmblem).Forget();
        }

        private async UniTaskVoid CreateAsync(string name, EGuildJoinPolicy policy, int emblemNo)
        {
            bool ok = await viewModel.CreateGuildAsync(name, policy, emblemNo);
            if (!ok)
            {
                return;
            }
            // Created → the player is now the master of a new guild; close the popup and open the HUD.
            RequestClose();
            guildHudService.OpenHud();
        }

        // ───────────────────── Shared helpers ─────────────────────

        private async UniTask ApplyBackgroundAsync(VisualElement target, string address, CancellationToken ct)
        {
            try
            {
                // Missing emblem art resolves to the shared FallbackSprite inside the icon service.
                Texture2D tex = await iconService.LoadIconAsync(address, ct);
                if (tex == null || ct.IsCancellationRequested || target == null)
                {
                    return;
                }
                target.style.backgroundImage = new StyleBackground(tex);
            }
            catch (OperationCanceledException)
            {
            }
        }

        private string PolicyLabel(EGuildJoinPolicy policy)
        {
            return policy == EGuildJoinPolicy.Auto
                ? L("Loc_GuildJoin_Policy_Auto", "자동 가입")
                : L("Loc_GuildJoin_Policy_Approval", "승인 가입");
        }

        private string L(string key, string fallback) => CmsLocalization.Get(LocTable, key, fallback);

        private static void SetText(TextElement element, string text)
        {
            if (element != null)
            {
                element.text = text;
            }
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
            emblemIconCts?.Cancel();
            emblemIconCts?.Dispose();
        }
    }
}
