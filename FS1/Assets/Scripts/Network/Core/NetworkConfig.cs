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

        // PushClient.RunFetchLoopAsync가 fetch 응답 실패 시 다음 호출까지 대기하는 초.
        // 지수 백오프 아닌 고정 주기 — Spec Round 5 결정.
        [SerializeField, Range(1, 60)]
        private int pushdFetchRetryIntervalSec = 5;

        [Header("Protocol")]
        [SerializeField]
        private int c2lProtocolVersion = 5;

        [SerializeField]
        private int l2cProtocolVersion = 4;

        public string ServerAddress => serverAddress;
        public string PushdAddress => pushdAddress;
        public int PushdFetchRetryIntervalSec => pushdFetchRetryIntervalSec;
        public int C2LProtocolVersion => c2lProtocolVersion;
        public int L2CProtocolVersion => l2cProtocolVersion;

        // Constants (not configurable per build)
        public const string SessionHeaderKey = "X-Secret-Session";
        public const string ContentTypeJson = "application/json";
        public const string UserAgentValue = "FS1-Unity-Client";

        public static class Routes
        {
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
            public const string CrewStatus = "/secure/crew/status";
            public const string FleetStatus = "/secure/fleet/status";
            public const string FleetTarget = "/secure/fleet/target";
            public const string FleetArrive = "/secure/fleet/arrive";

            public const string CheatItem = "/secure/cheat/item";
            public const string CheatNewUniqueItem = "/secure/cheat/newUniqueItem";
            public const string CheatDelUniqueItem = "/secure/cheat/delUniqueItem";

            // pushd 등록 (lobbyd 측 라우트). 클라가 로그인 직후 1회 호출 → lobbyd가 notifier.RegisterUser RPC로 pushd에 세션 등록.
            public const string RegisterChat = "/secure/user/registerChat";

            // pushd 직접 라우트 (NetworkConfig.PushdAddress 와 조합). gin Group prefix 없이 그대로 사용.
            public const string PushdStatus = "/chat/status";
            public const string PushdFetch  = "/chat/fetch";
            public const string PushdMsg    = "/chat/msg";
        }
    }
}
