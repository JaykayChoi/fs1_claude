using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.L2C;
using FS1.Network.Errors;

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

        UniTask<NetworkResponse<Pong>> ReqPing();

        UniTask<NetworkResponse<L2C.ItemStatus>> ReqItemStatus(
            Action<L2C.ItemStatus> onSuccess = null,
            Action<Proto> onError = null);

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

        UniTask<NetworkResponse<L2C.CrewStatus>> ReqCrewStatus(
            Action<L2C.CrewStatus> onSuccess = null,
            Action<Proto> onError = null);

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
