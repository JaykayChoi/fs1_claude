using UnityEngine;

namespace FS1.Network.Core
{
    [CreateAssetMenu(fileName = "NetworkConfig", menuName = "FS1/Network Config")]
    public class NetworkConfig : ScriptableObject
    {
        private static NetworkConfig instance;

        public static NetworkConfig Instance
        {
            get
            {
                if (instance == null)
                {
                    instance = Resources.Load<NetworkConfig>("NetworkConfig");
                    if (instance == null)
                    {
                        Debug.LogWarning("[NetworkConfig] Not found in Resources/. Creating runtime defaults.");
                        instance = CreateInstance<NetworkConfig>();
                    }
                }
                return instance;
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

            public const string CheatItem = "/secure/cheat/item";
            public const string CheatNewUniqueItem = "/secure/cheat/newUniqueItem";
            public const string CheatDelUniqueItem = "/secure/cheat/delUniqueItem";
        }
    }
}
