using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.L2C;
using FS1.Network.Errors;

// Phase I AC #27 — [Idempotent] 마커는 5xx transient failure 에 대해
// SendWithRetry (jitter+backoff 3 retries) 적용 가능한 endpoint 임을 명시.
// 호출부 (LobbyClient.cs) 도 SendAsync → SendWithRetry 로 교체되어야 일관성.
//
// Eligibility 기준 (IdempotentAttribute.cs 의 명세):
//   - READ-only (*/status, */fetch, */get) → safe
//   - 가용성 체크 (uniqueness lookup) — 서버가 마지막 retry 에서만 commit → safe
//   - State-mutating writes (purchase, consume, move, etc.) — NOT eligible

namespace FS1.Network.Clients
{
    public interface ILobbyClient
    {
        NetworkSession Session { get; }
        event Action OnSessionExpired;
        event Action<string> OnNetworkError;
        event Action<Proto> OnServerError;

        void On<T>(Action<T> handler);
        void Off<T>(Action<T> handler);

        UniTask<NetworkResponse<Login>> ReqDevLogin(
            string account,
            string password,
            Action<Login> onSuccess = null,
            Action<Proto> onError = null);

        // ReqPing — 서버 keepalive. state 변경은 SessionUpdatedAt 갱신뿐이라
        // retry 가 동일 결과 (idempotent). client perspective 에서 5xx 잃으면
        // 다음 ping 까지 대기 — retry 로 즉시 회복.
        [Idempotent]
        UniTask<NetworkResponse<Pong>> ReqPing();

        [Idempotent]
        UniTask<NetworkResponse<L2C.ItemStatus>> ReqItemStatus(
            Action<L2C.ItemStatus> onSuccess = null,
            Action<Proto> onError = null);

        [Idempotent]
        UniTask<NetworkResponse<L2C.FacilityStatus>> ReqFacilityStatus(
            Action<L2C.FacilityStatus> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FacilityKeep>> ReqFacilityKeep(
            FacilityId facilityId,
            Action<L2C.FacilityKeep> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FacilityMove>> ReqFacilityMove(
            FacilityId facilityId, int posX, int posY,
            Action<L2C.FacilityMove> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FacilityBuy>> ReqFacilityBuy(
            FacilityNo facilityNo,
            Action<L2C.FacilityBuy> onSuccess = null,
            Action<Proto> onError = null);

        [Idempotent]
        UniTask<NetworkResponse<L2C.CrewStatus>> ReqCrewStatus(
            Action<L2C.CrewStatus> onSuccess = null,
            Action<Proto> onError = null);

        [Idempotent]
        UniTask<NetworkResponse<L2C.FleetStatus>> ReqFleetStatus(
            Action<L2C.FleetStatus> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FleetTarget>> ReqFleetTarget(
            int posX, int posY, int targetPosX, int targetPosY,
            Action<L2C.FleetTarget> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FleetArrive>> ReqFleetArrive(
            Action<L2C.FleetArrive> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.CheatItem>> ReqCheatItem(
            ItemNo no, long amount, int lv = 0,
            Action<L2C.CheatItem> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.CheatNewUniqueItem>> ReqCheatNewUniqueItem(
            ItemNo no,
            Action<L2C.CheatNewUniqueItem> onSuccess = null,
            Action<Proto> onError = null);

        // 클라 로그인 직후 1회 호출. lobbyd가 notifier.RegisterUser RPC로 pushd에 세션을 등록한다.
        // URL은 lobbyd /secure/user/registerChat (NetworkConfig.Routes.RegisterChat) — pushd 직통 아님.
        // 응답 본문은 비어 있음 (L2C.RegisterChat 는 marker 클래스).
        // 성공 시 caller(ClientNetworkBootstrap)가 PushClient.StartFetchLoop()를 호출.
        UniTask<NetworkResponse<L2C.RegisterChat>> ReqRegisterChat(
            Action<L2C.RegisterChat> onSuccess = null,
            Action<Proto> onError = null);
    }
}
