using Cysharp.Threading.Tasks;
using FS1.Network.Clients;

namespace FS1.Backend.Remote
{
    // ILobbyClient 의 [Idempotent] status fetch 들을 순차 호출하여 모든 Store 를 채운다
    // (item -> crew -> facility -> fleet -> mail -> track). 각 fetch 는 NetworkClientBase 의
    // SendWithRetry 로 5xx jitter retry 자동 적용 (AC #27). 순서는 부하 의존적이다 —
    // LoadAllAsync 본문 주석 참조 (crew 는 facility+fleet 앞, track 은 store 완료 래치로 마지막).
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
            // SERIAL by ordering constraint — each status MUST be awaited before the next
            // (never fire-and-forget / parallel). The server derives state across domains
            // during this sweep, so the order is load-bearing:
            //   item -> crew -> facility -> fleet -> mail -> track
            //   - item/status loads BEFORE facility/status: facility/status is now ALSO a write
            //     path — it settles elapsed production for all facilities in one batch, CONSUMING
            //     materials. The server needs the inventory loaded to compute/consume, and rejects
            //     facility/status with CodeInvalidState if the item (or crew) store is not yet loaded.
            //   - crew/status loads FIRST (before facility AND fleet): the facility and fleet
            //     status responses derive each entity's assigned_crew_no from the already-loaded
            //     crew, so crew must land before either. facility/status's batch settlement reads
            //     that derived AssignedCrewNo (only a crewed facility produces), so crew must precede
            //     facility for that reason too.
            //   - track/status runs LAST: it latches store.IsComplete (the whole post-login
            //     store is only "complete" once every preceding domain has landed). Sending
            //     track early, or in parallel, would latch completeness before the store is
            //     actually filled.
            // ORDER IS LOAD-BEARING — do not reorder (see the block comment above):
            await lobby.ReqItemStatus();     // MUST precede facility (facility/status consumes inventory)
            await lobby.ReqCrewStatus();     // MUST precede facility + fleet (they derive assigned_crew_no)
            await lobby.ReqFacilityStatus(); // settles production: needs item + crew loaded, else CodeInvalidState
            await lobby.ReqFleetStatus();
            await lobby.ReqMailStatus();
            await lobby.ReqPortStatus();     // MUST precede track — warms the server port store so crew/port_status works
            await lobby.ReqTrackStatus();    // MUST be LAST — latches store.IsComplete
        }
    }
}
