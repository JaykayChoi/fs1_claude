#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Remote
{
    // Server-backed ICheatBackend: thin pass-through to ILobbyClient. Dev-only.
    public sealed class RemoteCheatBackend : ICheatBackend
    {
        private readonly ILobbyClient lobby;

        public RemoteCheatBackend(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public UniTask<NetworkResponse<CheatItem>> CheatItemAsync(
            ItemNo no, long amount, int lv = 0,
            Action<CheatItem> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqCheatItem(no, amount, lv, onSuccess, onError);

        public UniTask<NetworkResponse<CheatNewUniqueItem>> CheatNewUniqueItemAsync(
            ItemNo no,
            Action<CheatNewUniqueItem> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqCheatNewUniqueItem(no, onSuccess, onError);

        public UniTask<NetworkResponse<CheatDelUniqueItem>> CheatDelUniqueItemAsync(
            ItemId id,
            Action<CheatDelUniqueItem> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqCheatDelUniqueItem(id, onSuccess, onError);

        public UniTask<NetworkResponse<CheatMail>> CheatMailAsync(
            MailNo cmsId, string title, string body, string attachment, int expirationSec,
            Action<CheatMail> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqCheatMail(cmsId, title, body, attachment, expirationSec, onSuccess, onError);

        public UniTask<NetworkResponse<CheatMail>> CheatPendingMailAsync(
            MailNo cmsId, string title, string body, string attachment, int expirationSec,
            Action<CheatMail> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqCheatPendingMail(cmsId, title, body, attachment, expirationSec, onSuccess, onError);

        public UniTask<NetworkResponse<CheatMainQuestGoTo>> CheatMainQuestGoToAsync(
            MainQuestNo mainQuestNo,
            Action<CheatMainQuestGoTo> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqCheatMainQuestGoTo(mainQuestNo, onSuccess, onError);

        public UniTask<NetworkResponse<CheatStorageLevel>> CheatStorageLevelAsync(
            int level,
            Action<CheatStorageLevel> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqCheatStorageLevel(level, onSuccess, onError);

        public UniTask<NetworkResponse<CheatFacilityProducingStart>> CheatFacilityProducingStartAsync(
            FacilityId facilityId, int elapsedSec,
            Action<CheatFacilityProducingStart> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqCheatFacilityProducingStart(facilityId, elapsedSec, onSuccess, onError);
    }
}
#endif
