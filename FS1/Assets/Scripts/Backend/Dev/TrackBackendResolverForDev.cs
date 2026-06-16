// TrackBackendResolverForDev is the DEV-build runtime dispatcher for ITrackBackend —
// reads BuildMode at call time and delegates to the matching backend. Mirrors
// FacilityBackendResolverForDev. Steam release registers LocalTrackBackend directly;
// network/mobile builds register RemoteTrackBackend directly.
#if FS1_INCLUDE_LOCALBACKEND
using System;
using Cysharp.Threading.Tasks;
using FS1.Backend.Local;
using FS1.Backend.Remote;
using FS1.Cms;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Dev
{
    // 주입되는 LocalTrackBackend 는 ILocalStatusLoader 로 등록된 것과 SAME 단일
    // 인스턴스다 — 로더가 채운 LocalTrackModel 을 보상 검증이 그대로 읽는다
    // (두 번 등록 = 두 인스턴스 = 빈 모델 검증 함정; RunBootDiSmoke 가 가드).
    public sealed class TrackBackendResolverForDev : ITrackBackend
    {
        private readonly IReadOnlyBuildModeState buildMode;
        private readonly RemoteTrackBackend remote;
        private readonly LocalTrackBackend local;

        public TrackBackendResolverForDev(
            IReadOnlyBuildModeState buildMode,
            RemoteTrackBackend remote,
            LocalTrackBackend local)
        {
            this.buildMode = buildMode;
            this.remote = remote;
            this.local = local;
        }

        public UniTask<NetworkResponse<TrackMainQuestAccept>> AcceptMainQuestAsync(
            MainQuestNo mainQuestNo,
            Action<TrackMainQuestAccept> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.AcceptMainQuestAsync(mainQuestNo, onSuccess, onError)
                : remote.AcceptMainQuestAsync(mainQuestNo, onSuccess, onError);

        public UniTask<NetworkResponse<TrackMainQuestReward>> RewardMainQuestAsync(
            Action<TrackMainQuestReward> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.RewardMainQuestAsync(onSuccess, onError)
                : remote.RewardMainQuestAsync(onSuccess, onError);

        public UniTask<NetworkResponse<TrackMainQuestComplete>> CompleteMainQuestAsync(
            MainQuestNo mainQuestNo,
            Action<TrackMainQuestComplete> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.CompleteMainQuestAsync(mainQuestNo, onSuccess, onError)
                : remote.CompleteMainQuestAsync(mainQuestNo, onSuccess, onError);
    }
}
#endif
