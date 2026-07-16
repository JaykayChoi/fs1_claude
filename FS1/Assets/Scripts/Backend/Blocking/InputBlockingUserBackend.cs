using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Models.Application;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Blocking
{
    /// <summary>
    /// Default-on input-blocking decorator for the User onboarding port. The single
    /// op (first-time nickname registration) blocks — it is a one-shot confirm gesture
    /// worth guarding against double-submit. Forwards through
    /// <see cref="IServerRequestBlockService.Track"/>; the composition root binds this
    /// as the public <see cref="IUserBackend"/> via a factory injecting the concrete.
    /// </summary>
    public sealed class InputBlockingUserBackend : IUserBackend
    {
        private readonly IUserBackend inner;
        private readonly IServerRequestBlockService blockService;

        public InputBlockingUserBackend(
            IUserBackend inner,
            IServerRequestBlockService blockService)
        {
            this.inner = inner;
            this.blockService = blockService;
        }

        public UniTask<NetworkResponse<RegisterNickname>> RegisterNicknameAsync(
            string nickname,
            Action<RegisterNickname> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.RegisterNicknameAsync(nickname, onSuccess, onError),
                "User.RegisterNickname");

        public UniTask<NetworkResponse<ExpandTile>> ExpandTileAsync(
            Action<ExpandTile> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.ExpandTileAsync(onSuccess, onError),
                "User.ExpandTile");

        // Profile edits are user-gesture confirm writes — block (do NOT exempt), like the
        // other User-domain mutations, guarding against double-submit.
        public UniTask<NetworkResponse<ProfileSetImage>> SetProfileImageAsync(
            CrewNo crewNo,
            Action<ProfileSetImage> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.SetProfileImageAsync(crewNo, onSuccess, onError),
                "User.SetProfileImage");

        public UniTask<NetworkResponse<ProfileSetIntro>> SetProfileIntroAsync(
            string intro,
            Action<ProfileSetIntro> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.SetProfileIntroAsync(intro, onSuccess, onError),
                "User.SetProfileIntro");
    }
}
