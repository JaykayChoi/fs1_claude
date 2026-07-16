using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Clients;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Remote
{
    // Server-backed IUserBackend: thin pass-through to ILobbyClient.
    public sealed class RemoteUserBackend : IUserBackend
    {
        private readonly ILobbyClient lobby;

        public RemoteUserBackend(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public UniTask<NetworkResponse<RegisterNickname>> RegisterNicknameAsync(
            string nickname,
            Action<RegisterNickname> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqRegisterNickname(nickname, onSuccess, onError);

        public UniTask<NetworkResponse<ExpandTile>> ExpandTileAsync(
            Action<ExpandTile> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqExpandTile(onSuccess, onError);

        public UniTask<NetworkResponse<ProfileSetImage>> SetProfileImageAsync(
            CrewNo crewNo,
            Action<ProfileSetImage> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqProfileSetImage(crewNo, onSuccess, onError);

        public UniTask<NetworkResponse<ProfileSetIntro>> SetProfileIntroAsync(
            string intro,
            Action<ProfileSetIntro> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqProfileSetIntro(intro, onSuccess, onError);
    }
}
