using Cysharp.Threading.Tasks;
using UnityEngine;
using VContainer;
using FS1.Core.Config;
using FS1.Network.Clients;

namespace FS1.Network
{
    /// <summary>
    /// Drives periodic /ping requests once the session is valid.
    /// </summary>
    /// <remarks>
    /// Cadence comes from <see cref="GameConfig.pingIntervalSec"/> (designer-
    /// editable in the Inspector). The interval must stay below the server's
    /// SessionTimeoutSec so the session never expires between pings.
    ///
    /// <c>NetworkSession.ScheduleNextPing</c> / <c>ShouldPing</c> still exist
    /// but are no longer consulted from this driver — the file is documented
    /// as do-not-modify, so the legacy methods stay in place as dead-ish code
    /// rather than being deleted in this change.
    /// </remarks>
    public sealed class ClientNetworkBootstrap : MonoBehaviour
    {
        [Tooltip("Project GameConfig asset. Inspector-assigned. " +
                 "Provides pingIntervalSec for the /ping cadence.")]
        [SerializeField]
        private GameConfig gameConfig;

        private ILobbyClient lobbyClient;
        // Local cadence anchor. -infinity-ish initial value so the first
        // ping fires as soon as the session becomes valid.
        private float nextPingTime;

        [Inject]
        public void Construct(ILobbyClient lobbyClient)
        {
            this.lobbyClient = lobbyClient;
        }

        private void Update()
        {
            if (lobbyClient == null || gameConfig == null)
            {
                return;
            }
            if (!lobbyClient.Session.IsValid)
            {
                return;
            }
            if (Time.realtimeSinceStartup < nextPingTime)
            {
                return;
            }

            nextPingTime = Time.realtimeSinceStartup + gameConfig.pingIntervalSec;
            lobbyClient.ReqPing().Forget();
        }
    }
}
