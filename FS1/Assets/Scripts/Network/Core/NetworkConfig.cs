namespace FS1.Network.Core
{
    public static class NetworkConfig
    {
        public static string ServerAddress { get; set; } = "http://127.0.0.1:9001";

        public const int C2LProtocolVersion = 5;
        public const int L2CProtocolVersion = 4;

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
        }
    }
}
