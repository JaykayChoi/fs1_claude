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
    /// Default-on input-blocking decorator for the Track (main-quest) mutation port.
    /// Accept / Reward / Complete all block (player-or-flow gestures that mutate quest
    /// state). Forwards through <see cref="IServerRequestBlockService.Track"/>; the
    /// composition root binds this as the public <see cref="ITrackBackend"/> via a
    /// factory that injects the underlying concrete as <c>inner</c>.
    ///
    /// HIGHEST-RISK rebind: LocalTrackBackend is ALSO the cross-domain GetItem
    /// accumulation entry point that Mail / Cheat / Facility inject as the CONCRETE
    /// (.AsSelf). That injection resolves LocalTrackBackend directly — NOT this
    /// decorator and NOT the ITrackBackend port — so same-transaction accumulation
    /// correctly bypasses the block (it is not a player-facing request). The decorator
    /// only wraps the public ITrackBackend mutation port. RunBootDiSmoke 1c
    /// (RunSingleTrackInstance) keys off the .AsSelf() concrete + the ILocalStatusLoader
    /// collection, neither touched here, so it stays green.
    /// </summary>
    public sealed class InputBlockingTrackBackend : ITrackBackend
    {
        private readonly ITrackBackend inner;
        private readonly IServerRequestBlockService blockService;

        public InputBlockingTrackBackend(
            ITrackBackend inner,
            IServerRequestBlockService blockService)
        {
            this.inner = inner;
            this.blockService = blockService;
        }

        public UniTask<NetworkResponse<TrackMainQuestAccept>> AcceptMainQuestAsync(
            MainQuestNo mainQuestNo,
            Action<TrackMainQuestAccept> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.AcceptMainQuestAsync(mainQuestNo, onSuccess, onError),
                "Track.AcceptMainQuest");

        public UniTask<NetworkResponse<TrackMainQuestReward>> RewardMainQuestAsync(
            Action<TrackMainQuestReward> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.RewardMainQuestAsync(onSuccess, onError),
                "Track.RewardMainQuest");

        public UniTask<NetworkResponse<TrackMainQuestComplete>> CompleteMainQuestAsync(
            MainQuestNo mainQuestNo,
            Action<TrackMainQuestComplete> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.CompleteMainQuestAsync(mainQuestNo, onSuccess, onError),
                "Track.CompleteMainQuest");
    }
}
