using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Remote
{
    // Server-backed ITrackBackend: thin pass-through to ILobbyClient.
    public sealed class RemoteTrackBackend : ITrackBackend
    {
        private readonly ILobbyClient lobby;

        public RemoteTrackBackend(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public UniTask<NetworkResponse<TrackMainQuestAccept>> AcceptMainQuestAsync(
            MainQuestNo mainQuestNo,
            Action<TrackMainQuestAccept> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqTrackMainQuestAccept(mainQuestNo, onSuccess, onError);

        public UniTask<NetworkResponse<TrackMainQuestReward>> RewardMainQuestAsync(
            Action<TrackMainQuestReward> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqTrackMainQuestReward(onSuccess, onError);

        public UniTask<NetworkResponse<TrackMainQuestComplete>> CompleteMainQuestAsync(
            MainQuestNo mainQuestNo,
            Action<TrackMainQuestComplete> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqTrackMainQuestComplete(mainQuestNo, onSuccess, onError);
    }
}
