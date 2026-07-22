using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Navigation;
using FS1.Models;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.ViewModels.Friend
{
    // Store-backed ViewModel for the 친구 팝업 (FriendPopupView) — the four-tab social panel
    // (친구 목록 / 친구 요청 / 친구 추가 / 추천 친구). It is the sole owner of every backend call the
    // popup makes; the View never touches a Store, a backend port, CMS, or the icon service (MVVM:
    // View → ViewModel → backend port, CLIENT_RULE §3/§10.2). No UI Toolkit type leaks in here — the
    // View subscribes to the plain DataChanged / Toast signals, exactly like GuildJoinPopupViewModel.
    //
    // Data sourcing (deliberate, because the Store shares one slice between recommend and search):
    //   • 친구 목록 roster  → IFriendStore.Friends (the last friend/list publish).
    //   • presence overlay  → IFriendStore.Presence (the last friend/presence publish), indexed by
    //                          UserId; a friend's live Online / LastLogin comes from here when present,
    //                          otherwise from the roster row itself.
    //   • incoming/outgoing → captured from the friend/list RESPONSE directly — FriendStore does NOT
    //                          cache the request lists (its class-header states this), so we hold the
    //                          last response's IncomingRequests / OutgoingRequests here.
    //   • search results    → captured from the friend/search RESPONSE into our OWN list. friend/search
    //                          and friend/recommend share the Store's single `Recommend` slice
    //                          (FriendStore.HandleFriendSearch overwrites it), so relying on the Store
    //                          would let the two tabs clobber each other — we keep them apart in the VM.
    //   • recommend         → captured from the friend/recommend RESPONSE into a SEPARATE list, same
    //                          reason as above.
    //
    // After EVERY mutation (respond / delete / block / addRequest) we re-run friend/list (+ friend/
    // presence) so the roster and request lists refresh from the authoritative reads — the mutation
    // responses are their own empty L2C types (FriendRespond/…), not a FriendList, so they carry no
    // roster to ingest.
    //
    // Single-player (Steam localbackend) note: LocalFriendBackend returns EMPTY reads and no-op-success
    // mutations by design (the release friend graph is empty), so all four tabs render their intended
    // empty states there — that is correct, not broken.
    public sealed class FriendPopupViewModel
    {
        private readonly IFriendStore store;
        private readonly IFriendBackend backend;
        private readonly ICmsProvider cms;
        private readonly IItemIconService iconService;

        // Navigation owner for entering a friend's homestead in visitor mode. VisitAsync hands the
        // backend's read-only homestead snapshot to LoadFriendVisitAsync, which seeds the visit state
        // and runs the gated full HomesteadScene reload — the VM never touches scenes/HUD directly.
        private readonly IGameSceneService gameScene;

        // Captured from the last friend/list response (the Store does not cache these).
        private readonly List<FriendSummary> incoming = new List<FriendSummary>();
        private readonly List<FriendSummary> outgoing = new List<FriendSummary>();

        // Kept apart from the Store's shared recommend/search slice (see class header).
        private readonly List<FriendSummary> searchResults = new List<FriendSummary>();
        private readonly List<FriendSummary> recommendResults = new List<FriendSummary>();

        // Presence overlay: UserId → the presence row carrying live Online / LastLoginUnixSec.
        private readonly Dictionary<UserId, FriendSummary> presenceByUser = new Dictionary<UserId, FriendSummary>();

        // Session-local "요청됨" set: UserIds the player pressed 친구 요청 on this open. The candidate
        // lists (search / recommend) are not re-fetched after a request, so this flips the row's button
        // to 요청됨 immediately without a fake server round-trip.
        private readonly HashSet<UserId> requested = new HashSet<UserId>();

        // Raised after any read/mutation refresh completes — the View re-renders the active tab.
        public event Action DataChanged;

        // Transient user feedback (already localized) — the View forwards it to ToastMsg.Show.
        public event Action<string> Toast;

        // Raised after a successful 방문하기 so the View dismisses the friend popup before the visitor
        // world reveals (otherwise the panel would sit over the reloaded homestead). The VM must not
        // touch the View / PopupManager (MVVM), so it signals close as a plain event exactly like it
        // signals DataChanged / Toast; the View wires this to its own RequestClose.
        public event Action CloseRequested;

        public FriendPopupViewModel(
            IFriendStore store, IFriendBackend backend, ICmsProvider cms, IItemIconService iconService,
            IGameSceneService gameScene)
        {
            this.store = store;
            this.backend = backend;
            this.cms = cms;
            this.iconService = iconService;
            this.gameScene = gameScene;
        }

        // ───────────────────── Read-only slices the View renders ─────────────────────

        public IReadOnlyList<FriendSummary> Friends => store.Friends;
        public IReadOnlyList<FriendSummary> Incoming => incoming;
        public IReadOnlyList<FriendSummary> Outgoing => outgoing;
        public IReadOnlyList<FriendSummary> SearchResults => searchResults;
        public IReadOnlyList<FriendSummary> Recommend => recommendResults;

        public int FriendCount => store.Friends.Count;
        public int ReceivedCount => incoming.Count;
        public int SentCount => outgoing.Count;

        public bool IsRequested(UserId id) => requested.Contains(id);

        // Live online state for a roster row: prefer the presence overlay (fresher), fall back to the
        // roster row's own Online flag when presence has no entry for this user.
        public bool IsOnline(FriendSummary friend)
        {
            if (friend == null)
            {
                return false;
            }
            if (presenceByUser.TryGetValue(friend.UserId, out FriendSummary p) && p != null)
            {
                return p.Online;
            }
            return friend.Online;
        }

        // Last-seen unix seconds for the offline "N일 전" text — presence overlay first, else the row.
        public long LastSeenUnix(FriendSummary friend)
        {
            if (friend == null)
            {
                return 0;
            }
            if (presenceByUser.TryGetValue(friend.UserId, out FriendSummary p) && p != null && p.LastLoginUnixSec > 0)
            {
                return p.LastLoginUnixSec;
            }
            return friend.LastLoginUnixSec;
        }

        // "Lv.{n}" — FriendSummary.Level is already the resolved player level (no CMS derivation).
        public string LevelText(int level)
        {
            return string.Format(L("Loc_Friend_LvFmt", "Lv.{0}"), level);
        }

        // Human relative last-seen for an offline friend, derived from LastLoginUnixSec vs wall-clock.
        // Wall-clock (not IGameClock) is fine — this is a cosmetic "was online ~ago" label, not a
        // gameplay-authoritative time. Missing/zero stamp → the plain "오프라인" fallback.
        public string LastSeenText(FriendSummary friend)
        {
            long last = LastSeenUnix(friend);
            if (last <= 0)
            {
                return L("Loc_Friend_Offline", "오프라인");
            }
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long delta = now - last;
            if (delta < 60)
            {
                return L("Loc_Friend_LastSeen_JustNow", "방금 전");
            }
            if (delta < 3600)
            {
                return string.Format(L("Loc_Friend_LastSeen_MinFmt", "{0}분 전"), delta / 60);
            }
            if (delta < 86400)
            {
                return string.Format(L("Loc_Friend_LastSeen_HourFmt", "{0}시간 전"), delta / 3600);
            }
            if (delta < 604800)
            {
                return string.Format(L("Loc_Friend_LastSeen_DayFmt", "{0}일 전"), delta / 86400);
            }
            return string.Format(L("Loc_Friend_LastSeen_WeekFmt", "{0}주 전"), delta / 604800);
        }

        // ───────────────────── Reads ─────────────────────

        // friend/list (roster + incoming/outgoing) then friend/presence (live online). Both publish to
        // the Store; we additionally capture the request lists the Store does not cache. This is the
        // single refresh path the list + requests tabs use, and every mutation ends by calling it.
        public async UniTask LoadListAsync()
        {
            NetworkResponse<FriendList> listResp = await backend.ListAsync();
            incoming.Clear();
            outgoing.Clear();
            if (listResp.IsSuccess && listResp.Data != null)
            {
                if (listResp.Data.IncomingRequests != null)
                {
                    incoming.AddRange(listResp.Data.IncomingRequests);
                }
                if (listResp.Data.OutgoingRequests != null)
                {
                    outgoing.AddRange(listResp.Data.OutgoingRequests);
                }
            }

            // Presence for the list tab's online/offline split — updates the Store's Presence slice,
            // from which we rebuild the UserId overlay index.
            await backend.PresenceAsync();
            RebuildPresenceIndex();

            DataChanged?.Invoke();
        }

        // friend/recommend — captured into our own list (not the shared Store slice).
        public async UniTask LoadRecommendAsync()
        {
            NetworkResponse<FriendRecommend> resp = await backend.RecommendAsync();
            recommendResults.Clear();
            if (resp.IsSuccess && resp.Data?.Friends != null)
            {
                recommendResults.AddRange(resp.Data.Friends);
            }
            DataChanged?.Invoke();
        }

        // friend/search — server-scoped nickname substring search; captured into our own list.
        public async UniTask SearchAsync(string text)
        {
            NetworkResponse<FriendSearch> resp = await backend.SearchAsync(text ?? string.Empty);
            searchResults.Clear();
            if (resp.IsSuccess && resp.Data?.Friends != null)
            {
                searchResults.AddRange(resp.Data.Friends);
            }
            DataChanged?.Invoke();
        }

        // ───────────────────── Mutations (each ends by refreshing the list) ─────────────────────

        // friend/visit — enter the friend's homestead in read-only visitor mode. Fetch the READ-ONLY
        // homestead snapshot (owner summary + facility placement) from the backend port, then hand the
        // payload to the navigation owner: IGameSceneService.LoadFriendVisitAsync seeds IFriendVisitState
        // and runs a gated full HomesteadScene reload so the fresh scope builds in visitor mode. On
        // success we ALSO close the friend popup so the revealed visitor world is not left sitting behind
        // the panel. Re-visit (already visiting A, tapping 방문하기 on B) flows through this exact path —
        // LoadFriendVisitAsync reseeds + reloads into B, so no special-casing is needed here.
        //
        // Reject/error path: we do NOTHING extra. The transport layer already surfaces the mapped
        // ServerError toast (NetworkClientBase.HandleError → ServerErrorService) on a handle:toast reject,
        // exactly as this VM's other mutations (RespondAsync / DeleteAsync / …) rely on — so there is no
        // explicit error toast here. An EMPTY success payload (single-player localbackend visit, or a
        // friend with nothing placed) is handled INSIDE LoadFriendVisitAsync — it toasts and stays — so
        // this method does not guard for it.
        public async UniTask VisitAsync(FriendSummary friend)
        {
            if (friend == null)
            {
                return;
            }
            NetworkResponse<FriendVisit> resp = await backend.VisitAsync(friend.UserId);
            if (!resp.IsSuccess || resp.Data == null)
            {
                return;
            }
            // Close first so the popup is dismissed before the scene reload begins, then hand off the
            // snapshot to the navigation owner.
            CloseRequested?.Invoke();
            await gameScene.LoadFriendVisitAsync(resp.Data);
        }

        // friend/respond — accept (true) or decline (false) an incoming request, then re-read the list.
        public async UniTask RespondAsync(FriendSummary friend, bool accept)
        {
            if (friend == null)
            {
                return;
            }
            NetworkResponse<FriendRespond> resp = await backend.RespondAsync(friend.UserId, accept);
            if (resp.IsSuccess)
            {
                Toast?.Invoke(accept
                    ? string.Format(L("Loc_Friend_Toast_Accepted", "{0} 선장과 친구가 되었습니다"), friend.Name)
                    : L("Loc_Friend_Toast_Declined", "친구 요청을 거절했습니다"));
                await LoadListAsync();
            }
        }

        // friend/delete — remove an established friend (both edges), then re-read the list.
        public async UniTask DeleteAsync(FriendSummary friend)
        {
            if (friend == null)
            {
                return;
            }
            NetworkResponse<FriendDelete> resp = await backend.DeleteAsync(friend.UserId);
            if (resp.IsSuccess)
            {
                Toast?.Invoke(string.Format(L("Loc_Friend_Toast_Deleted", "{0} 선장을 친구 목록에서 삭제했습니다"), friend.Name));
                await LoadListAsync();
            }
        }

        // friend/block — mutually block a user, then re-read the list (a blocked user leaves the roster).
        public async UniTask BlockAsync(FriendSummary friend)
        {
            if (friend == null)
            {
                return;
            }
            NetworkResponse<FriendBlock> resp = await backend.BlockAsync(friend.UserId);
            if (resp.IsSuccess)
            {
                Toast?.Invoke(string.Format(L("Loc_Friend_Toast_Blocked", "{0} 선장을 차단했습니다"), friend.Name));
                await LoadListAsync();
            }
        }

        // friend/addRequest — send a friend request to a candidate. Marks the candidate 요청됨 locally
        // (the candidate list is not re-fetched) and re-reads the list so the outgoing tab updates.
        public async UniTask AddRequestAsync(FriendSummary friend)
        {
            if (friend == null || requested.Contains(friend.UserId))
            {
                return;
            }
            NetworkResponse<FriendAddRequest> resp = await backend.AddRequestAsync(friend.UserId);
            if (resp.IsSuccess)
            {
                requested.Add(friend.UserId);
                Toast?.Invoke(string.Format(L("Loc_Friend_Toast_Requested", "{0} 선장에게 친구 요청을 보냈습니다"), friend.Name));
                await LoadListAsync();
            }
        }

        // ───────────────────── Avatar ─────────────────────

        // Resolve a friend's crew portrait: ProfileImageNo is a crew_no → CmsCrewRow.Sprite address →
        // the icon service's Texture2D (which resolves missing art to the shared FallbackSprite). Returns
        // null when the crew row / sprite address is absent, so the View keeps the initial-letter avatar.
        // Owning the CMS + icon lookup here keeps the View a pure adapter (it only applies the texture
        // and guards against a stale load). The InnPopup crew-portrait path this mirrors lives on the
        // View side; here it is centralized because a Store-less popup View must not inject CMS.
        public async UniTask<Texture2D> LoadPortraitAsync(int profileImageNo, CancellationToken ct)
        {
            if (profileImageNo <= 0)
            {
                return null;
            }
            CmsCrewRow crew = cms.GetCrew(profileImageNo);
            string address = crew != null ? crew.Sprite : null;
            if (string.IsNullOrEmpty(address))
            {
                return null;
            }
            return await iconService.LoadIconAsync(address, ct);
        }

        // ───────────────────── Helpers ─────────────────────

        private void RebuildPresenceIndex()
        {
            presenceByUser.Clear();
            foreach (FriendSummary p in store.Presence)
            {
                if (p != null)
                {
                    presenceByUser[p.UserId] = p;
                }
            }
        }

        // CommonUI code-driven message table (LOCALIZATION.md §B2); returns the Korean fallback when the
        // key is missing (the string-table .asset entries are added later — the fallbacks display now).
        private static string L(string key, string fallback) => CmsLocalization.Get("CommonUI", key, fallback);
    }
}
