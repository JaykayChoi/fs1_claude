using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Popup;
using FS1.Core.Toast;
using FS1.Core.UI;
using FS1.Models.Application;
using FS1.Network;
using FS1.ViewModels.Friend;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Friend
{
    /// <summary>
    /// 친구 팝업 — the centered modal social panel (a PopupView, not a HUD overlay), based on
    /// reference/claude_design/friend/project/친구 시스템.dc.html. Four tabs switched by a `.hidden`
    /// toggle: 친구 목록 (List) / 친구 요청 (Requests) / 친구 추가 (Add) / 추천 친구 (Recommend), plus an
    /// inline confirm modal (삭제 / 차단) the popup owns itself (NOT the shared ConfirmPopup, since the
    /// popup owns its chrome).
    ///
    /// MVVM: this View is a pure adapter — it queries elements, paints rows/cards, and forwards clicks
    /// to <see cref="FriendPopupViewModel"/>. It injects ONLY the ViewModel (no Store, no backend port,
    /// no CMS, no icon service — those all live behind the VM). Real data only: the drop-list design
    /// elements (settlement, population, investment rank, friend-code add, "함께 아는 선장 N명") are not
    /// rendered because the server has no data for them. Empty states are styled deliberately — in the
    /// single-player (Steam localbackend) build the friend graph is intentionally empty.
    ///
    /// ViewKey => EUiView.FriendPopup reports open/close to PopupVisibilityState (quest seam, unused today).
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class FriendPopupView : PopupViewBase
    {
        private const string LocTable = "CommonUI";

        private enum FriendTab
        {
            List,
            Requests,
            Add,
            Recommend,
        }

        private FriendPopupViewModel viewModel;

        private FriendTab activeTab = FriendTab.List;
        // 친구 요청 sub-tab: true = 받은 요청 (received), false = 보낸 요청 (sent).
        private bool receivedSubtab = true;

        // The friend the confirm modal is about to act on, and whether the action is 차단 (else 삭제).
        private FriendSummary confirmTarget;
        private bool confirmIsBlock;

        // Per-render icon-load cancellation: replaced (cancel+dispose old) at the start of every
        // RenderActive so a stale portrait load from the previous render/tab never binds to a new row.
        private CancellationTokenSource avatarIconCts;

        // ── Header ──
        private Label titleLabel;
        private Label countLabel;
        private Button closeButton;

        // ── Tabs ──
        private Button tabListBtn;
        private Button tabRequestsBtn;
        private Button tabAddBtn;
        private Button tabRecommendBtn;
        private Label tabListLabel;
        private Label tabRequestsLabel;
        private Label tabAddLabel;
        private Label tabRecommendLabel;
        private Label tabListCount;
        private Label tabRequestsCount;

        // ── Panels ──
        private VisualElement panelList;
        private VisualElement panelRequests;
        private VisualElement panelAdd;
        private VisualElement panelRecommend;

        // ── List tab ──
        private Label listTotalLabel;
        private TextField listSearchField;
        private Label listSearchPh;
        private ScrollView listScroll;
        private VisualElement onlineSection;
        private Label onlineLabel;
        private Label onlineCount;
        private VisualElement onlineList;
        private VisualElement offlineSection;
        private Label offlineLabel;
        private Label offlineCount;
        private VisualElement offlineList;
        private Label listEmpty;

        // ── Requests tab ──
        private Button subtabReceived;
        private Button subtabSent;
        private Label subtabReceivedLabel;
        private Label subtabSentLabel;
        private Label subtabReceivedCount;
        private Label subtabSentCount;
        private ScrollView reqScroll;
        private VisualElement reqList;
        private Label reqEmpty;

        // ── Add tab ──
        private TextField addSearchField;
        private Label addSearchPh;
        private Button addSearchBtn;
        private Label addHeading;
        private ScrollView addScroll;
        private VisualElement addList;
        private Label addEmpty;

        // ── Recommend tab ──
        private Label recTitle;
        private Label recSub;
        private ScrollView recScroll;
        private VisualElement recGrid;
        private Label recEmpty;

        // ── Confirm modal ──
        private VisualElement confirmRoot;
        private Label confirmTitle;
        private Label confirmMsg;
        private Button confirmCancel;
        private Button confirmOk;

        protected override EUiView? ViewKey => EUiView.FriendPopup;

        [Inject]
        public void Construct(FriendPopupViewModel viewModel)
        {
            this.viewModel = viewModel;
        }

        // ───────────────────── PopupViewBase hooks ─────────────────────

        protected override void OnFirstOpen()
        {
            QueryElements();
            WireEvents();
            SetupScrolls();
            viewModel.DataChanged += RenderActive;
            viewModel.Toast += OnToast;
            // The VM raises CloseRequested after a successful 방문하기; RequestClose (PopupViewBase)
            // hides + unregisters this popup so the visitor homestead reveals over a dismissed panel.
            viewModel.CloseRequested += RequestClose;
            RefreshLocale();
        }

        protected override void OnPopupOpened()
        {
            // Every open starts clean on the 친구 목록 tab with empty search fields.
            confirmTarget = null;
            SetHidden(confirmRoot, true);
            if (listSearchField != null)
            {
                listSearchField.SetValueWithoutNotify(string.Empty);
            }
            if (addSearchField != null)
            {
                addSearchField.SetValueWithoutNotify(string.Empty);
            }
            UpdatePlaceholder(listSearchField, listSearchPh);
            UpdatePlaceholder(addSearchField, addSearchPh);
            receivedSubtab = true;
            SetTab(FriendTab.List);
        }

        protected override void OnLocaleChanged()
        {
            RefreshLocale();
            RenderActive();
        }

        protected override void OnDestroy()
        {
            if (viewModel != null)
            {
                viewModel.DataChanged -= RenderActive;
                viewModel.Toast -= OnToast;
                viewModel.CloseRequested -= RequestClose;
            }
            avatarIconCts?.Cancel();
            avatarIconCts?.Dispose();
            base.OnDestroy();
        }

        private void OnToast(string message)
        {
            ToastMsg.Show(message);
        }

        // ───────────────────── Element query + wiring ─────────────────────

        private void QueryElements()
        {
            titleLabel = root.Q<Label>("friend-popup__title");
            countLabel = root.Q<Label>("friend-popup__count");
            closeButton = root.Q<Button>("friend-popup__close");

            tabListBtn = root.Q<Button>("friend-popup__tab-list");
            tabRequestsBtn = root.Q<Button>("friend-popup__tab-requests");
            tabAddBtn = root.Q<Button>("friend-popup__tab-add");
            tabRecommendBtn = root.Q<Button>("friend-popup__tab-recommend");
            tabListLabel = root.Q<Label>("friend-popup__tab-list-label");
            tabRequestsLabel = root.Q<Label>("friend-popup__tab-requests-label");
            tabAddLabel = root.Q<Label>("friend-popup__tab-add-label");
            tabRecommendLabel = root.Q<Label>("friend-popup__tab-recommend-label");
            tabListCount = root.Q<Label>("friend-popup__tab-list-count");
            tabRequestsCount = root.Q<Label>("friend-popup__tab-requests-count");

            panelList = root.Q<VisualElement>("friend-popup__panel-list");
            panelRequests = root.Q<VisualElement>("friend-popup__panel-requests");
            panelAdd = root.Q<VisualElement>("friend-popup__panel-add");
            panelRecommend = root.Q<VisualElement>("friend-popup__panel-recommend");

            listTotalLabel = root.Q<Label>("friend-popup__list-total");
            listSearchField = root.Q<TextField>("friend-popup__list-search");
            listSearchPh = root.Q<Label>("friend-popup__list-search-ph");
            listScroll = root.Q<ScrollView>("friend-popup__list-scroll");
            onlineSection = root.Q<VisualElement>("friend-popup__online-section");
            onlineLabel = root.Q<Label>("friend-popup__online-label");
            onlineCount = root.Q<Label>("friend-popup__online-count");
            onlineList = root.Q<VisualElement>("friend-popup__online-list");
            offlineSection = root.Q<VisualElement>("friend-popup__offline-section");
            offlineLabel = root.Q<Label>("friend-popup__offline-label");
            offlineCount = root.Q<Label>("friend-popup__offline-count");
            offlineList = root.Q<VisualElement>("friend-popup__offline-list");
            listEmpty = root.Q<Label>("friend-popup__list-empty");

            subtabReceived = root.Q<Button>("friend-popup__subtab-received");
            subtabSent = root.Q<Button>("friend-popup__subtab-sent");
            subtabReceivedLabel = root.Q<Label>("friend-popup__subtab-received-label");
            subtabSentLabel = root.Q<Label>("friend-popup__subtab-sent-label");
            subtabReceivedCount = root.Q<Label>("friend-popup__subtab-received-count");
            subtabSentCount = root.Q<Label>("friend-popup__subtab-sent-count");
            reqScroll = root.Q<ScrollView>("friend-popup__req-scroll");
            reqList = root.Q<VisualElement>("friend-popup__req-list");
            reqEmpty = root.Q<Label>("friend-popup__req-empty");

            addSearchField = root.Q<TextField>("friend-popup__add-search");
            addSearchPh = root.Q<Label>("friend-popup__add-search-ph");
            addSearchBtn = root.Q<Button>("friend-popup__add-search-btn");
            addHeading = root.Q<Label>("friend-popup__add-heading");
            addScroll = root.Q<ScrollView>("friend-popup__add-scroll");
            addList = root.Q<VisualElement>("friend-popup__add-list");
            addEmpty = root.Q<Label>("friend-popup__add-empty");

            recTitle = root.Q<Label>("friend-popup__rec-title");
            recSub = root.Q<Label>("friend-popup__rec-sub");
            recScroll = root.Q<ScrollView>("friend-popup__rec-scroll");
            recGrid = root.Q<VisualElement>("friend-popup__rec-grid");
            recEmpty = root.Q<Label>("friend-popup__rec-empty");

            confirmRoot = root.Q<VisualElement>("friend-popup__confirm");
            confirmTitle = root.Q<Label>("friend-popup__confirm-title");
            confirmMsg = root.Q<Label>("friend-popup__confirm-msg");
            confirmCancel = root.Q<Button>("friend-popup__confirm-cancel");
            confirmOk = root.Q<Button>("friend-popup__confirm-ok");
        }

        private void WireEvents()
        {
            if (closeButton != null) closeButton.clicked += RequestClose;

            if (tabListBtn != null) tabListBtn.clicked += () => SetTab(FriendTab.List);
            if (tabRequestsBtn != null) tabRequestsBtn.clicked += () => SetTab(FriendTab.Requests);
            if (tabAddBtn != null) tabAddBtn.clicked += () => SetTab(FriendTab.Add);
            if (tabRecommendBtn != null) tabRecommendBtn.clicked += () => SetTab(FriendTab.Recommend);

            if (listSearchField != null) listSearchField.RegisterValueChangedCallback(OnListSearchChanged);
            if (addSearchField != null) addSearchField.RegisterValueChangedCallback(OnAddSearchChanged);
            if (addSearchBtn != null) addSearchBtn.clicked += OnAddSearchClicked;

            if (subtabReceived != null) subtabReceived.clicked += () => SetReqSubtab(true);
            if (subtabSent != null) subtabSent.clicked += () => SetReqSubtab(false);

            if (confirmCancel != null) confirmCancel.clicked += CloseConfirm;
            if (confirmOk != null) confirmOk.clicked += OnConfirmOk;
        }

        private void SetupScrolls()
        {
            EnableDragScroll(listScroll);
            EnableDragScroll(reqScroll);
            EnableDragScroll(addScroll);
            EnableDragScroll(recScroll);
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
            SetText(titleLabel, L("Loc_Friend_Title", "친구"));

            SetText(tabListLabel, L("Loc_Friend_Tab_List", "친구 목록"));
            SetText(tabRequestsLabel, L("Loc_Friend_Tab_Requests", "친구 요청"));
            SetText(tabAddLabel, L("Loc_Friend_Tab_Add", "친구 추가"));
            SetText(tabRecommendLabel, L("Loc_Friend_Tab_Recommend", "추천 친구"));

            SetText(onlineLabel, L("Loc_Friend_Online", "온라인"));
            SetText(offlineLabel, L("Loc_Friend_Offline", "오프라인"));
            SetText(listSearchPh, L("Loc_Friend_Search_Placeholder", "친구 검색"));

            SetText(subtabReceivedLabel, L("Loc_Friend_Requests_Received", "받은 요청"));
            SetText(subtabSentLabel, L("Loc_Friend_Requests_Sent", "보낸 요청"));

            SetText(addSearchPh, L("Loc_Friend_Add_Placeholder", "닉네임 검색"));
            SetText(addSearchBtn, L("Loc_Friend_Search", "검색"));
            SetText(addHeading, L("Loc_Friend_Add_Heading", "검색 결과"));

            SetText(recTitle, L("Loc_Friend_Recommend_Title", "추천 선장"));
            SetText(recSub, L("Loc_Friend_Recommend_Sub", "함께 항해하면 좋을 선장들을 골라봤어요"));

            SetText(confirmCancel, L("Loc_Friend_Cancel", "취소"));
        }

        // ───────────────────── Tab switching ─────────────────────

        private void SetTab(FriendTab tab)
        {
            activeTab = tab;

            SetHidden(panelList, tab != FriendTab.List);
            SetHidden(panelRequests, tab != FriendTab.Requests);
            SetHidden(panelAdd, tab != FriendTab.Add);
            SetHidden(panelRecommend, tab != FriendTab.Recommend);

            tabListBtn?.EnableInClassList("friend-popup__tab--active", tab == FriendTab.List);
            tabRequestsBtn?.EnableInClassList("friend-popup__tab--active", tab == FriendTab.Requests);
            tabAddBtn?.EnableInClassList("friend-popup__tab--active", tab == FriendTab.Add);
            tabRecommendBtn?.EnableInClassList("friend-popup__tab--active", tab == FriendTab.Recommend);

            // Cached-popup ScrollViews keep their offset across opens/tab switches — reset the active
            // panel's scroll so it starts at the top (UI_TOOLKIT §3).
            ResetScroll(ActiveScroll());

            // Kick the active tab's data load; the fetch raises DataChanged → re-render when it lands.
            switch (tab)
            {
                case FriendTab.List:
                case FriendTab.Requests:
                    // Both the roster and the incoming/outgoing request lists come from friend/list
                    // (+ friend/presence for the list tab), so both tabs share this one load.
                    LoadListSafe().Forget();
                    break;
                case FriendTab.Recommend:
                    LoadRecommendSafe().Forget();
                    break;
                case FriendTab.Add:
                    // Search-driven — no auto fetch; render whatever the last search returned.
                    break;
                default:
                    break;
            }

            RenderActive();
        }

        private void SetReqSubtab(bool received)
        {
            receivedSubtab = received;
            ResetScroll(reqScroll);
            RenderRequests();
        }

        private ScrollView ActiveScroll()
        {
            switch (activeTab)
            {
                case FriendTab.List:
                    return listScroll;
                case FriendTab.Requests:
                    return reqScroll;
                case FriendTab.Add:
                    return addScroll;
                case FriendTab.Recommend:
                    return recScroll;
                default:
                    return null;
            }
        }

        // ───────────────────── Rendering ─────────────────────

        private void RenderActive()
        {
            // New render pass → cancel any in-flight avatar loads from the previous pass (stale-load
            // guard, part 1 of 2; the per-element userData check is part 2 in LoadAvatarAsync).
            ReplaceCts(ref avatarIconCts);

            switch (activeTab)
            {
                case FriendTab.List:
                    RenderList();
                    break;
                case FriendTab.Requests:
                    RenderRequests();
                    break;
                case FriendTab.Add:
                    RenderAdd();
                    break;
                case FriendTab.Recommend:
                    RenderRecommend();
                    break;
                default:
                    break;
            }

            UpdateCounts();
        }

        private void RenderList()
        {
            if (onlineList == null || offlineList == null)
            {
                return;
            }
            onlineList.Clear();
            offlineList.Clear();

            string query = listSearchField != null ? (listSearchField.value ?? string.Empty).Trim() : string.Empty;

            int online = 0;
            int offline = 0;
            foreach (FriendSummary f in viewModel.Friends)
            {
                if (f == null)
                {
                    continue;
                }
                if (query.Length > 0 && (f.Name == null || f.Name.IndexOf(query, System.StringComparison.OrdinalIgnoreCase) < 0))
                {
                    continue;
                }
                bool isOnline = viewModel.IsOnline(f);
                if (isOnline)
                {
                    onlineList.Add(BuildFriendRow(f, true));
                    online++;
                }
                else
                {
                    offlineList.Add(BuildFriendRow(f, false));
                    offline++;
                }
            }

            SetText(listTotalLabel, string.Format(L("Loc_Friend_TotalFmt", "전체 {0}명의 동료"), viewModel.FriendCount));
            SetText(onlineCount, online.ToString());
            SetText(offlineCount, offline.ToString());
            SetHidden(onlineSection, online == 0);
            SetHidden(offlineSection, offline == 0);

            bool empty = online == 0 && offline == 0;
            SetHidden(listScroll, empty);
            SetHidden(listEmpty, !empty);
            SetText(listEmpty, query.Length > 0
                ? L("Loc_Friend_Empty_Search", "검색 결과가 없습니다")
                : L("Loc_Friend_Empty_List", "아직 친구가 없습니다"));
        }

        private void RenderRequests()
        {
            if (reqList == null)
            {
                return;
            }
            reqList.Clear();

            subtabReceived?.EnableInClassList("friend-popup__subtab--active", receivedSubtab);
            subtabSent?.EnableInClassList("friend-popup__subtab--active", !receivedSubtab);
            SetText(subtabReceivedCount, viewModel.ReceivedCount.ToString());
            SetText(subtabSentCount, viewModel.SentCount.ToString());

            IReadOnlyList<FriendSummary> rows = receivedSubtab ? viewModel.Incoming : viewModel.Outgoing;
            for (int i = 0; i < rows.Count; i++)
            {
                FriendSummary f = rows[i];
                if (f == null)
                {
                    continue;
                }
                reqList.Add(receivedSubtab ? BuildReceivedRow(f) : BuildSentRow(f));
            }

            bool empty = rows.Count == 0;
            SetHidden(reqScroll, empty);
            SetHidden(reqEmpty, !empty);
            SetText(reqEmpty, receivedSubtab
                ? L("Loc_Friend_Empty_Received", "받은 친구 요청이 없습니다")
                : L("Loc_Friend_Empty_Sent", "보낸 친구 요청이 없습니다"));
        }

        private void RenderAdd()
        {
            if (addList == null)
            {
                return;
            }
            addList.Clear();

            IReadOnlyList<FriendSummary> rows = viewModel.SearchResults;
            for (int i = 0; i < rows.Count; i++)
            {
                FriendSummary f = rows[i];
                if (f == null)
                {
                    continue;
                }
                addList.Add(BuildAddRow(f));
            }

            bool empty = rows.Count == 0;
            SetHidden(addScroll, empty);
            SetHidden(addEmpty, !empty);
            SetText(addEmpty, L("Loc_Friend_Empty_Search", "일치하는 선장을 찾을 수 없습니다"));
        }

        private void RenderRecommend()
        {
            if (recGrid == null)
            {
                return;
            }
            recGrid.Clear();

            IReadOnlyList<FriendSummary> rows = viewModel.Recommend;
            for (int i = 0; i < rows.Count; i++)
            {
                FriendSummary f = rows[i];
                if (f == null)
                {
                    continue;
                }
                // Every 3rd card ends a row (3-column grid) — drop its right margin so the row is flush.
                recGrid.Add(BuildRecCard(f, (i % 3) == 2));
            }

            bool empty = rows.Count == 0;
            SetHidden(recScroll, empty);
            SetHidden(recEmpty, !empty);
            SetText(recEmpty, L("Loc_Friend_Empty_Recommend", "추천할 선장이 없습니다"));
        }

        private void UpdateCounts()
        {
            int friends = viewModel.FriendCount;
            int received = viewModel.ReceivedCount;

            SetText(countLabel, friends.ToString());

            SetText(tabListCount, friends.ToString());
            SetHidden(tabListCount, friends == 0);
            SetText(tabRequestsCount, received.ToString());
            SetHidden(tabRequestsCount, received == 0);
        }

        // ───────────────────── Row / card builders ─────────────────────

        // A friend-list row: avatar (+ presence dot) + name/level/status + [방문하기, 삭제, 차단].
        private VisualElement BuildFriendRow(FriendSummary f, bool online)
        {
            var row = new VisualElement();
            row.AddToClassList("friend-popup__row");
            row.Add(BuildAvatar(f, online, true));

            var body = new VisualElement();
            body.AddToClassList("friend-popup__row-body");
            body.Add(BuildNameLine(f, online));
            var status = new Label(online ? L("Loc_Friend_Online", "온라인") : viewModel.LastSeenText(f));
            status.AddToClassList("friend-popup__row-status");
            if (online)
            {
                status.AddToClassList("friend-popup__row-status--online");
            }
            body.Add(status);
            row.Add(body);

            var actions = new VisualElement();
            actions.AddToClassList("friend-popup__row-actions");
            actions.Add(GoldButton(L("Loc_Friend_Visit", "방문하기"), () => VisitSafe(f).Forget()));
            actions.Add(GhostButton(L("Loc_Friend_Delete", "삭제"), () => OpenConfirm(f, false)));
            actions.Add(GhostButton(L("Loc_Friend_Block", "차단"), () => OpenConfirm(f, true)));
            row.Add(actions);
            return row;
        }

        // A received-request row: avatar + name/level + [수락, 거절].
        private VisualElement BuildReceivedRow(FriendSummary f)
        {
            var row = new VisualElement();
            row.AddToClassList("friend-popup__row");
            row.Add(BuildAvatar(f, false, false));

            var body = new VisualElement();
            body.AddToClassList("friend-popup__row-body");
            body.Add(BuildNameLine(f, false));
            row.Add(body);

            var actions = new VisualElement();
            actions.AddToClassList("friend-popup__row-actions");
            actions.Add(GoldButton(L("Loc_Friend_Accept", "수락"), () => RespondSafe(f, true).Forget()));
            actions.Add(GhostButton(L("Loc_Friend_Decline", "거절"), () => RespondSafe(f, false).Forget()));
            row.Add(actions);
            return row;
        }

        // A sent-request row: avatar + name/level + [요청 보냄 badge, 취소].
        private VisualElement BuildSentRow(FriendSummary f)
        {
            var row = new VisualElement();
            row.AddToClassList("friend-popup__row");
            row.Add(BuildAvatar(f, false, false));

            var body = new VisualElement();
            body.AddToClassList("friend-popup__row-body");
            body.Add(BuildNameLine(f, false));
            row.Add(body);

            var actions = new VisualElement();
            actions.AddToClassList("friend-popup__row-actions");
            var badge = new Label(L("Loc_Friend_RequestSent", "요청 보냄"));
            badge.AddToClassList("friend-popup__sent-badge");
            actions.Add(badge);
            // 취소 is rendered DISABLED on purpose: IFriendBackend exposes NO cancel-outgoing-request op.
            // RespondAsync only answers an INCOMING request, and DeleteAsync removes an ESTABLISHED
            // friend (both edges) — neither cancels a pending OUTGOING request. Faking it would silently
            // do the wrong thing, so the button is inert until such a backend op exists.
            var cancel = GhostButton(L("Loc_Friend_Cancel", "취소"), null);
            cancel.SetEnabled(false);
            actions.Add(cancel);
            row.Add(actions);
            return row;
        }

        // An add-search-result row: avatar + name/level + [친구 요청] or the 요청됨 state chip.
        private VisualElement BuildAddRow(FriendSummary f)
        {
            var row = new VisualElement();
            row.AddToClassList("friend-popup__row");
            row.Add(BuildAvatar(f, false, false));

            var body = new VisualElement();
            body.AddToClassList("friend-popup__row-body");
            body.Add(BuildNameLine(f, false));
            row.Add(body);

            var actions = new VisualElement();
            actions.AddToClassList("friend-popup__row-actions");
            if (viewModel.IsRequested(f.UserId))
            {
                actions.Add(RequestedChip());
            }
            else
            {
                actions.Add(GoldButton(L("Loc_Friend_Add", "친구 요청"), () => AddRequestSafe(f).Forget()));
            }
            row.Add(actions);
            return row;
        }

        // A recommend card: avatar + name/level on top, full-width [친구 추가] / 요청됨 below.
        private VisualElement BuildRecCard(FriendSummary f, bool rowEnd)
        {
            var card = new VisualElement();
            card.AddToClassList("friend-popup__rec-card");
            if (rowEnd)
            {
                card.AddToClassList("friend-popup__rec-card--rowend");
            }

            var head = new VisualElement();
            head.AddToClassList("friend-popup__rec-card-head");
            head.Add(BuildAvatar(f, false, false));
            var col = new VisualElement();
            col.AddToClassList("friend-popup__rec-card-col");
            col.Add(BuildNameLine(f, false));
            head.Add(col);
            card.Add(head);

            if (viewModel.IsRequested(f.UserId))
            {
                var chip = RequestedChip();
                chip.AddToClassList("friend-popup__rec-card-action");
                card.Add(chip);
            }
            else
            {
                var btn = GoldButton(L("Loc_Friend_AddShort", "친구 추가"), () => AddRequestSafe(f).Forget());
                btn.AddToClassList("friend-popup__rec-card-action");
                card.Add(btn);
            }
            return card;
        }

        // Name + level chip line shared by every row/card. `online` only affects the name's tint.
        private VisualElement BuildNameLine(FriendSummary f, bool online)
        {
            var nameLine = new VisualElement();
            nameLine.AddToClassList("friend-popup__row-nameline");
            var name = new Label(f.Name);
            name.AddToClassList("friend-popup__row-name");
            if (!online)
            {
                name.AddToClassList("friend-popup__row-name--offline");
            }
            nameLine.Add(name);
            var lv = new Label(viewModel.LevelText(f.Level));
            lv.AddToClassList("friend-popup__row-level");
            nameLine.Add(lv);
            return nameLine;
        }

        // Avatar circle: initial-letter fallback + (optionally) a presence dot; the real crew portrait
        // paints over the background asynchronously and hides the initial. `showDot` is off for
        // request/add/recommend candidates (no presence context there).
        private VisualElement BuildAvatar(FriendSummary f, bool online, bool showDot)
        {
            var avatar = new VisualElement();
            avatar.AddToClassList("friend-popup__avatar");

            var initial = new Label(NameInitial(f.Name));
            initial.AddToClassList("friend-popup__avatar-initial");
            initial.pickingMode = PickingMode.Ignore;
            avatar.Add(initial);

            if (showDot)
            {
                var dot = new VisualElement();
                dot.AddToClassList("friend-popup__avatar-dot");
                dot.AddToClassList(online ? "friend-popup__avatar-dot--online" : "friend-popup__avatar-dot--offline");
                dot.pickingMode = PickingMode.Ignore;
                avatar.Add(dot);
            }

            LoadAvatarAsync(avatar, initial, f.ProfileImageNo, avatarIconCts.Token).Forget();
            return avatar;
        }

        // Load the crew portrait (via the VM: ProfileImageNo → crew Sprite → icon texture) and paint it
        // over the avatar background, hiding the initial. Stale-load guard mirrors
        // InnPopupView.LoadCardPortraitAsync: the requested ProfileImageNo is stamped on the element's
        // userData, and a load that resolves after the element was rebound (or after the per-render CTS
        // cancelled) is dropped — so a recycled row can never show the wrong avatar.
        private async UniTaskVoid LoadAvatarAsync(VisualElement avatar, Label initial, int profileImageNo, CancellationToken ct)
        {
            if (avatar == null || profileImageNo <= 0)
            {
                return;
            }
            avatar.userData = profileImageNo;
            try
            {
                Texture2D tex = await viewModel.LoadPortraitAsync(profileImageNo, ct);
                if (tex == null || ct.IsCancellationRequested)
                {
                    return;
                }
                if (!(avatar.userData is int requested) || requested != profileImageNo)
                {
                    return;
                }
                avatar.style.backgroundImage = new StyleBackground(tex);
                if (initial != null)
                {
                    initial.style.display = DisplayStyle.None;
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        // ───────────────────── Confirm modal ─────────────────────

        private void OpenConfirm(FriendSummary f, bool isBlock)
        {
            confirmTarget = f;
            confirmIsBlock = isBlock;
            SetText(confirmTitle, isBlock
                ? L("Loc_Friend_ConfirmBlock_Title", "친구 차단")
                : L("Loc_Friend_ConfirmDelete_Title", "친구 삭제"));
            SetText(confirmMsg, string.Format(isBlock
                ? L("Loc_Friend_ConfirmBlock_Msg", "{0} 선장을 차단할까요?")
                : L("Loc_Friend_ConfirmDelete_Msg", "{0} 선장을 친구 목록에서 삭제할까요?"), f.Name));
            SetText(confirmOk, isBlock
                ? L("Loc_Friend_Block", "차단")
                : L("Loc_Friend_Delete", "삭제"));
            SetHidden(confirmRoot, false);
        }

        private void CloseConfirm()
        {
            confirmTarget = null;
            SetHidden(confirmRoot, true);
        }

        private void OnConfirmOk()
        {
            FriendSummary f = confirmTarget;
            bool block = confirmIsBlock;
            CloseConfirm();
            if (f == null)
            {
                return;
            }
            if (block)
            {
                BlockSafe(f).Forget();
            }
            else
            {
                DeleteSafe(f).Forget();
            }
        }

        // ───────────────────── Search field handlers ─────────────────────

        private void OnListSearchChanged(ChangeEvent<string> evt)
        {
            UpdatePlaceholder(listSearchField, listSearchPh);
            // The list search is a client-side name filter over the already-loaded roster (no server
            // round-trip), so re-render immediately. Replace the avatar-load CTS first so the previous
            // keystroke's in-flight portrait loads are cancelled instead of stacking per keystroke
            // (RenderList itself does not own the CTS — only RenderActive replaces it).
            if (activeTab == FriendTab.List)
            {
                ReplaceCts(ref avatarIconCts);
                RenderList();
            }
        }

        private void OnAddSearchChanged(ChangeEvent<string> evt)
        {
            UpdatePlaceholder(addSearchField, addSearchPh);
        }

        private void OnAddSearchClicked()
        {
            string term = addSearchField != null ? addSearchField.value : string.Empty;
            SearchSafe(term).Forget();
        }

        // ───────────────────── Fire-and-forget backend wrappers ─────────────────────

        private async UniTaskVoid LoadListSafe()
        {
            try
            {
                await viewModel.LoadListAsync();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        private async UniTaskVoid LoadRecommendSafe()
        {
            try
            {
                await viewModel.LoadRecommendAsync();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        private async UniTaskVoid SearchSafe(string term)
        {
            try
            {
                await viewModel.SearchAsync(term);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        private async UniTaskVoid VisitSafe(FriendSummary f)
        {
            try
            {
                await viewModel.VisitAsync(f);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        private async UniTaskVoid RespondSafe(FriendSummary f, bool accept)
        {
            try
            {
                await viewModel.RespondAsync(f, accept);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        private async UniTaskVoid DeleteSafe(FriendSummary f)
        {
            try
            {
                await viewModel.DeleteAsync(f);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        private async UniTaskVoid BlockSafe(FriendSummary f)
        {
            try
            {
                await viewModel.BlockAsync(f);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        private async UniTaskVoid AddRequestSafe(FriendSummary f)
        {
            try
            {
                await viewModel.AddRequestAsync(f);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        // ───────────────────── Small element factories / helpers ─────────────────────

        private static Button GoldButton(string text, Action onClick)
        {
            var b = new Button();
            b.AddToClassList("friend-popup__gold-btn");
            b.text = text;
            if (onClick != null)
            {
                b.clicked += onClick;
            }
            return b;
        }

        private static Button GhostButton(string text, Action onClick)
        {
            var b = new Button();
            b.AddToClassList("friend-popup__ghost-btn");
            b.text = text;
            if (onClick != null)
            {
                b.clicked += onClick;
            }
            return b;
        }

        private Label RequestedChip()
        {
            var chip = new Label(L("Loc_Friend_Requested", "요청됨"));
            chip.AddToClassList("friend-popup__requested");
            return chip;
        }

        private static string NameInitial(string name)
        {
            return string.IsNullOrEmpty(name) ? string.Empty : name.Substring(0, 1);
        }

        private void UpdatePlaceholder(TextField field, Label placeholder)
        {
            if (field == null || placeholder == null)
            {
                return;
            }
            SetHidden(placeholder, !string.IsNullOrEmpty(field.value));
        }

        private static void ResetScroll(ScrollView sv)
        {
            if (sv != null)
            {
                sv.scrollOffset = Vector2.zero;
            }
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
    }
}
