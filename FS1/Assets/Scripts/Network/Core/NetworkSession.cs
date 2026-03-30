using System.Collections.Generic;
using UnityEngine;
using FS1.Cms;
using FS1.Network.L2C;

namespace FS1.Network.Core
{
    public sealed class NetworkSession
    {
        private const float PingMarginSeconds = 30f;

        public string SessionId { get; private set; }
        public bool IsValid => !string.IsNullOrEmpty(SessionId);
        public float SessionTimeoutSec { get; private set; }
        public float NextPingTime { get; private set; }

        public AccountId AccountId { get; private set; }
        public UserId UserId { get; private set; }
        public string Nickname { get; private set; }
        public int ResetCycleHour { get; private set; }
        public int ResetCycleWeekday { get; private set; }
        public int ResetCycleDay { get; private set; }
        public int ServersPerCluster { get; private set; }
        public string ServerLocale { get; private set; }

        public void SetSession(string sessionId, int timeoutSec)
        {
            SessionId = sessionId;
            SessionTimeoutSec = timeoutSec;
            ScheduleNextPing();
        }

        public void StoreLoginData(Login login)
        {
            SessionId = login.SessionId;
            AccountId = login.AccountId;
            UserId = login.UserId;
            Nickname = login.Nickname;
            SessionTimeoutSec = login.SessionTimeoutSec;
            ResetCycleHour = login.ResetCycleHour;
            ResetCycleWeekday = login.ResetCycleWeekday;
            ResetCycleDay = login.ResetCycleDay;
            ServersPerCluster = login.ServersPerCluster;
            ServerLocale = login.ServerLocale;
            ScheduleNextPing();
        }

        public void ClearSession()
        {
            SessionId = null;
            SessionTimeoutSec = 0f;
            NextPingTime = 0f;
            AccountId = default;
            UserId = default;
            Nickname = null;
            ResetCycleHour = 0;
            ResetCycleWeekday = 0;
            ResetCycleDay = 0;
            ServersPerCluster = 0;
            ServerLocale = null;
        }

        public Dictionary<string, string> GetSessionHeaders()
        {
            if (!IsValid)
            {
                return new Dictionary<string, string>();
            }

            return new Dictionary<string, string>
            {
                { NetworkConfig.SessionHeaderKey, SessionId },
            };
        }

        public bool ShouldPing()
        {
            return IsValid && Time.realtimeSinceStartup >= NextPingTime;
        }

        public void ScheduleNextPing()
        {
            NextPingTime = Time.realtimeSinceStartup
                + (SessionTimeoutSec - PingMarginSeconds);
        }
    }
}
