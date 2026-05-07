using UnityEngine;

namespace FS1.Network.Core
{
    [CreateAssetMenu(fileName = "NetworkConfig", menuName = "FS1/Network Config")]
    public class NetworkConfig : ScriptableObject
    {
        private static NetworkConfig singleton;

        public static NetworkConfig Instance
        {
            get
            {
                if (singleton == null)
                {
                    singleton = Resources.Load<NetworkConfig>("NetworkConfig");
                    if (singleton == null)
                    {
                        Debug.LogWarning("[NetworkConfig] Not found in Resources/. Creating runtime defaults.");
                        singleton = CreateInstance<NetworkConfig>();
                    }
                }
                return singleton;
            }
        }

        [Header("Server")]
        [SerializeField]
        private string serverAddress = "http://127.0.0.1:9001";

        [Header("Protocol")]
        [SerializeField]
        private int c2lProtocolVersion = 5;

        [SerializeField]
        private int l2cProtocolVersion = 4;

        public string ServerAddress => serverAddress;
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

            public const string CheatItem = "/secure/cheat/item";
            public const string CheatNewUniqueItem = "/secure/cheat/newUniqueItem";
            public const string CheatDelUniqueItem = "/secure/cheat/delUniqueItem";
        }
    }
}
