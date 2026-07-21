using UnityEngine;

namespace FS1.Network.Core
{
    [CreateAssetMenu(fileName = "NetworkConfig", menuName = "FS1/Network Config")]
    public class NetworkConfig : ScriptableObject
    {
        [Header("Server")]
        [SerializeField]
        private string serverAddress = "http://127.0.0.1:9001";

        // pushd /chat/* 엔드포인트의 base URL.
        // 기본값 :9022 — go/pushd/config/default.yml chat.bindAddr 와 일치.
        // (NotiSvc :9021 은 lobbyd→pushd 내부 RPC용이며 클라가 직접 호출 안 함.
        //  PrefSvc :9023 은 본 이터레이션 범위 외.)
        [SerializeField]
        private string pushdAddress = "http://127.0.0.1:9022";

        // gatewayd 의 /endpoint/status base URL. IStatusClient 가 부팅(최초 로그인)
        // 과 세션 복구 시 호출해서 lobbyd / pushd 의 동적 URL 을 받는다. IStatusClient
        // 는 항상 DI 에 등록되며(ProjectLifetimeScope), GameConfig.EnableGateway 가
        // false 면 SessionRecoveryManager 가 호출 자체를 skip 하므로 이 필드는 미사용
        // — NetworkConfig 의 hardcoded ServerAddress / PushdAddress 만 쓴다.
        // 기본값 :9000 — go/gatewayd/config/default.yml user.bindAddr 와 일치.
        [SerializeField]
        private string gatewayAddress = "http://127.0.0.1:9000";

        // PushClient.RunFetchLoopAsync가 fetch 응답 실패 시 다음 호출까지 대기하는 초.
        // 지수 백오프 아닌 고정 주기 — Spec Round 5 결정.
        [SerializeField, Range(1, 60)]
        private int pushdFetchRetryIntervalSec = 5;

        // Protocol versions are NOT configured here. LobbyClient sources them
        // from the codegen'd C2lProtocol.Version / L2cProtocol.Version constants
        // so they stay locked to the go server (descriptor YAML is the single source) —
        // a hand-maintained value here can silently drift from the go server and break
        // login with ProtocolVersionMismatch.

        // Runtime URL overrides — gatewayd /endpoint/status 응답으로 동적 갱신.
        // ScriptableObject 인스턴스 자체의 SerializeField 는 건드리지 않고
        // 별도 변수로 보관 (Editor 의 .asset 자동 저장 회피).
        // null/empty 면 SerializeField 값을 사용.
        //
        // Domain Reload (Editor recompile) 시 override 가 휘발되는 것은 의도된 동작 —
        // override 가 [SerializeField] 가 아니라 plain instance 필드라 ScriptableObject
        // 재로드 시 reset 됨. Reload 후 첫 OnSessionExpired 가 SessionRecoveryManager
        // 의 CallStatusAndApplyUrls 를 다시 호출 → ReqStatus 응답으로 override 가
        // 재적용되므로 사용자 체감 회복 시간 = 다음 session-expire 까지.
        private string serverAddressOverride;
        private string pushdAddressOverride;

        public string ServerAddress =>
            string.IsNullOrEmpty(serverAddressOverride) ? serverAddress : serverAddressOverride;
        public string PushdAddress =>
            string.IsNullOrEmpty(pushdAddressOverride) ? pushdAddress : pushdAddressOverride;
        public string GatewayAddress => gatewayAddress;
        public int PushdFetchRetryIntervalSec => pushdFetchRetryIntervalSec;

        // SessionRecoveryManager 가 IStatusClient.ReqStatus 응답의 ServerUrl /
        // ChatUrl 로 호출. 빈 문자열을 전달하면 SerializeField 기본값으로 fallback.
        public void SetRuntimeServerAddress(string url)
        {
            serverAddressOverride = url;
        }

        public void SetRuntimePushdAddress(string url)
        {
            pushdAddressOverride = url;
        }

        // Constants (not configurable per build)
        public const string SessionHeaderKey = "X-Secret-Session";
        public const string ContentTypeJson = "application/json";
        public const string UserAgentValue = "FS1-Unity-Client";

        public static class Routes
        {
            // localbackend 예외 (전체 localbackend 백엔드 맵은 LOCALBACKEND.md 참조):
            // - 로그인 라우트는 실제 서버 호출 없이 LocalAuthBackend가 합성 처리.
            // - chat(RegisterChat) / pushd / gateway 라우트는 STEAM_BUILD_MODE 제외 기능 — localbackend 구현 없음.
            public const string LoginDev = "/login/dev";
            public const string LoginGuest = "/login/guest";
            public const string LoginApple = "/login/apple";
            public const string LoginGoogle = "/login/google";
            public const string LoginEmail = "/login/email";
            public const string Ping = "/ping";
            public const string Logout = "/logout";
            public const string Verify = "/secure/verify";
            public const string ServiceStatus = "/serviceStatus";

            public const string ItemStatus = "/secure/item/status";
            public const string FacilityStatus = "/secure/facility/status";
            public const string FacilityKeep = "/secure/facility/keep";
            public const string FacilityMove = "/secure/facility/move";
            public const string FacilityBuy = "/secure/facility/buy";
            public const string FacilityLevelUpStorage = "/secure/facility/levelUpStorage";
            public const string FacilityAssignCrew = "/secure/facility/assignCrew";
            // Facility production endpoints (lobbyd /secure/facility/*; the localbackend
            // mirror lives in LocalFacilityBackend). changeProduction sets the recipe,
            // addProducedCount settles elapsed time into produced_count (consuming
            // materials), getProducedItems grants the produced output. The /secure
            // prefix matches every other facility route.
            public const string FacilityChangeProduction = "/secure/facility/changeProduction";
            public const string FacilityAddProducedCount = "/secure/facility/addProducedCount";
            public const string FacilityGetProducedItems = "/secure/facility/getProducedItems";
            // facility/getAllProducedItems — the "모두 획득" (harvest-all) batch counterpart of
            // getProducedItems: it collects EVERY eligible placed facility's settled output in one
            // round trip (Goods-headroom partial fill across the aggregate). Field-less request.
            public const string FacilityGetAllProducedItems = "/secure/facility/getAllProducedItems";
            public const string CrewStatus = "/secure/crew/status";
            // Port inn (여관) domain — port/status warms the server port store (boot
            // sweep, registered before track/status); crew/port_status fetches a port's
            // hireable-crew snapshot; crew/hire purchases one crew from the inn.
            public const string PortStatus = "/secure/port/status";
            public const string CrewPortStatus = "/secure/crew/port_status";
            public const string CrewHire = "/secure/crew/hire";
            public const string FleetStatus = "/secure/fleet/status";
            public const string FleetTarget = "/secure/fleet/target";
            public const string FleetPath = "/secure/fleet/path";
            public const string FleetArrive = "/secure/fleet/arrive";
            public const string FleetAssignCrew = "/secure/fleet/assignCrew";
            public const string FleetChangeFleet = "/secure/fleet/changeFleet";
            public const string FleetBuildShip = "/secure/fleet/buildShip";
            public const string FleetGetShip = "/secure/fleet/getShip";
            public const string AuctionStatus = "/secure/auction/status";
            public const string AuctionRegister = "/secure/auction/register";
            public const string AuctionQueryProducts = "/secure/auction/queryProducts";
            public const string AuctionQuerySalePrices = "/secure/auction/querySalePrices";
            public const string AuctionBuy = "/secure/auction/buy";
            public const string AuctionCancel = "/secure/auction/cancel";
            public const string AuctionReceiveProceeds = "/secure/auction/receiveProceeds";
            public const string AuctionReregister = "/secure/auction/reregister";

            public const string CheatItem = "/secure/cheat/item";
            public const string CheatNewUniqueItem = "/secure/cheat/newUniqueItem";
            public const string CheatDelUniqueItem = "/secure/cheat/delUniqueItem";
            public const string CheatStorageLevel = "/secure/cheat/storageLevel";
            public const string CheatFacilityProducingStart = "/secure/cheat/facilityProducingStart";

            // pushd 등록 (lobbyd 측 라우트). 클라가 로그인 직후 1회 호출 → lobbyd가 notifier.RegisterUser RPC로 pushd에 세션 등록.
            public const string RegisterChat = "/secure/user/registerChat";

            // Prologue cutscene watched ACK — idempotent on the server, fired
            // fire-and-forget at the cutscene's end (lobbyd /secure/user/*).
            public const string PrologueCompleted = "/secure/user/prologueCompleted";

            // First-time nickname registration (login/onboarding). Server handler
            // (lobbyd /secure/user/registerNickname) is EXEMPT from the store-complete
            // gate because the client calls it before the status sweep.
            public const string RegisterNickname = "/secure/user/registerNickname";

            // 공관(Gover) 영토 확장 요청 (lobbyd /secure/user/expandTile). 본문 없음 —
            // 서버가 저장된 homestead_expansion_count 로 다음 TileExpansion 행을 검증/차감한다.
            // registerNickname 과 달리 store-complete 게이트에서 면제되지 않는다: 확장 비용
            // 아이템 검증에 완전한 스토어가 필요하므로 facility/buy 와 동일하게 게이트를 통과해야 한다.
            public const string ExpandTile = "/secure/user/expandTile";

            // 프로필 편집 (lobbyd /secure/profile/*). setImage 는 보유 크루 아이콘(crew_no)을
            // 프로필 이미지로 지정, setIntro 는 한 줄 자기소개(룬 길이 ProfileIntroMaxLength 이하)를 설정.
            // 로그인 이후 호출이라 store-complete 게이트를 통과해야 한다. localbackend 미러는 LocalUserBackend.
            public const string ProfileSetImage = "/secure/profile/setImage";
            public const string ProfileSetIntro = "/secure/profile/setIntro";

            // pushd 직접 라우트 (NetworkConfig.PushdAddress 와 조합). gin Group prefix 없이 그대로 사용.
            public const string PushdStatus = "/status";
            public const string PushdFetch  = "/fetch";
            public const string PushdMsg    = "/chat/msg";

            // Mail routes (lobbyd /secure/mail/*).
            public const string MailStatus = "/secure/mail/status";
            public const string MailRead = "/secure/mail/read";
            public const string MailReceive = "/secure/mail/receive";
            public const string MailReceiveAll = "/secure/mail/receiveAll";
            public const string MailDelete = "/secure/mail/delete";
            public const string CheatMail = "/secure/cheat/mail";
            public const string CheatPendingMail = "/secure/cheat/pendingMail";

            // Track routes (lobbyd /secure/track/*).
            public const string TrackStatus = "/secure/track/status";
            public const string TrackMainQuestAccept = "/secure/track/mainquest/accept";
            public const string TrackMainQuestReward = "/secure/track/mainquest/reward";
            public const string TrackMainQuestComplete = "/secure/track/mainquest/complete";
            public const string CheatMainQuestGoTo = "/secure/cheat/mainQuestGoTo";

            // Item cargo routes (lobbyd /secure/item/*). loadCargo moves goods from the
            // itemstore into the fleet's hold; unloadCargo returns one type; unloadAllCargo
            // returns the entire hold in one batch. All three carry an updated Fleet +
            // ItemDiff. The localbackend mirror lives in LocalCargoBackend.
            public const string ItemLoadCargo = "/secure/item/loadCargo";
            public const string ItemUnloadCargo = "/secure/item/unloadCargo";
            public const string ItemUnloadAllCargo = "/secure/item/unloadAllCargo";

            // Trade routes (lobbyd /secure/trade/*). port_status is a read-only 시세
            // fetch (one port_goods per tradable goods sold at the port); buy is the
            // gold→cargo purchase. 교역소 is hidden in FS1_STEAM_RELEASE (US-016), so
            // these are never reached in the localbackend build.
            public const string TradePortStatus = "/secure/trade/port_status";
            public const string TradeBuy = "/secure/trade/buy";
            public const string TradeSell = "/secure/trade/sell";

            // Town routes (lobbyd /secure/town/*). invest is the gold→commerce-exp + per-port
            // accumulator investment (상업 발전/투자); the commerce/invest economy is the TOWN domain,
            // the trade 시세 domain reads a port's commerce level from it cross-domain.
            public const string TownInvest = "/secure/town/invest";

            // Guild routes (lobbyd /secure/guild/*). The full CRUD lifecycle + emblem + the shared
            // storage vault. These are surfaced to gameplay only through IGuildBackend (ports-always);
            // the RemoteGuildBackend adapter wraps the matching ReqGuild* on ILobbyClient. Chat + push
            // are NOT here — they are pushd/chat, on the STEAM_BUILD_MODE excluded list (no localbackend twin).
            public const string GuildCreate = "/secure/guild/create";
            public const string GuildJoin = "/secure/guild/join";
            public const string GuildApprove = "/secure/guild/approve";
            public const string GuildReject = "/secure/guild/reject";
            public const string GuildLeave = "/secure/guild/leave";
            public const string GuildKick = "/secure/guild/kick";
            public const string GuildTransferMaster = "/secure/guild/transferMaster";
            public const string GuildAppointVice = "/secure/guild/appointVice";
            public const string GuildRemoveVice = "/secure/guild/removeVice";
            public const string GuildDisband = "/secure/guild/disband";
            public const string GuildStatus = "/secure/guild/status";
            public const string GuildMembers = "/secure/guild/members";
            public const string GuildSearch = "/secure/guild/search";
            public const string GuildSetEmblem = "/secure/guild/setEmblem";
            public const string GuildSetNotice = "/secure/guild/setNotice";
            public const string GuildApplicants = "/secure/guild/applicants";
            public const string GuildNoticesGet = "/secure/guild/noticesGet";
            public const string GuildNoticesMarkRead = "/secure/guild/noticesMarkRead";
            public const string GuildStorageGet = "/secure/guild/storageGet";
            public const string GuildStorageDeposit = "/secure/guild/storageDeposit";
            public const string GuildStorageWithdraw = "/secure/guild/storageWithdraw";

            // Friend routes (lobbyd /secure/friend/*). Phase 1 graph: recommend/search/list/presence
            // reads + addRequest/respond/delete/block/unblock mutations. Surfaced to gameplay only
            // through IFriendBackend (ports-always); RemoteFriendBackend wraps the matching ReqFriend*
            // on ILobbyClient. Friend is an online feature — the localbackend list is empty by design.
            public const string FriendRecommend = "/secure/friend/recommend";
            public const string FriendSearch = "/secure/friend/search";
            public const string FriendList = "/secure/friend/list";
            public const string FriendPresence = "/secure/friend/presence";
            public const string FriendAddRequest = "/secure/friend/addRequest";
            public const string FriendRespond = "/secure/friend/respond";
            public const string FriendDelete = "/secure/friend/delete";
            public const string FriendBlock = "/secure/friend/block";
            public const string FriendUnblock = "/secure/friend/unblock";
            // friend/visit — Phase 3. A READ-ONLY homestead snapshot (owner summary + facility
            // placement) of any non-blocked same-server user; the container guestbook/help render in.
            public const string FriendVisit = "/secure/friend/visit";
            // friend/helpFacility — Phase 4. Help a friend's producing facility: grants the helper a
            // heart + raises 1:1 intimacy, and upserts the −10% boost window on the friend's facility.
            public const string FriendHelpFacility = "/secure/friend/helpFacility";

            // Guestbook routes (lobbyd /secure/guestbook/*). Phase 5 — cross-player 방명록 under the
            // friend domain: write/delete mutate an owner's book, list reads it. Surfaced to gameplay
            // through IFriendBackend (ports-always); RemoteFriendBackend wraps the matching
            // ReqGuestbook* on ILobbyClient. Stateful in localbackend (LocalFriendDatabase).
            public const string GuestbookWrite = "/secure/guestbook/write";
            public const string GuestbookDelete = "/secure/guestbook/delete";
            public const string GuestbookList = "/secure/guestbook/list";

            // gatewayd 직접 라우트 (NetworkConfig.GatewayAddress 와 조합).
            // /endpoint/status 가 multi-node 운영 시 클라에 동적 lobbyd / pushd URL 반환.
            public const string EndpointStatus = "/endpoint/status";
        }
    }
}
