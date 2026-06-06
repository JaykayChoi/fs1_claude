using Cysharp.Threading.Tasks;
using FS1.Network.Clients;

namespace FS1.Backend.Remote
{
    // ILobbyClient 의 4개 [Idempotent] status fetch (Item/Facility/Crew/Fleet) 를
    // 순차 호출하여 모든 Store 를 채운다. 각 fetch 는 NetworkClientBase 의
    // SendWithRetry 로 5xx jitter retry 자동 적용 (AC #27).
    //
    // 추가 status (e.g. 향후 Skill/Quest) 가 생기면 본 클래스에 한 줄씩 추가하면
    // LoginViewModel 과 SessionRecoveryManager 둘 다 자동으로 새 fetch 를 받는다.
    //
    // Renamed from PostLoginGameStateLoader as part of the NetworkBackend retrofit
    // (Phase 2): the "Network" prefix disambiguates it from the forthcoming
    // LocalPostLoginGameStateLoader that serves the Steam-mode path.
    public sealed class RemotePostLoginGameStateLoader : IPostLoginGameStateLoader
    {
        private readonly ILobbyClient lobby;

        public RemotePostLoginGameStateLoader(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public async UniTask LoadAllAsync()
        {
            await lobby.ReqItemStatus();
            await lobby.ReqFacilityStatus();
            await lobby.ReqCrewStatus();
            await lobby.ReqFleetStatus();
            await lobby.ReqMailStatus();
            await lobby.ReqTrackStatus();
        }
    }
}
