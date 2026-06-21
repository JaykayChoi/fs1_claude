#if FS1_INCLUDE_LOCALBACKEND && (UNITY_EDITOR || DEVELOPMENT_BUILD)
using System;
using Cysharp.Threading.Tasks;
using FS1.Backend;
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
    // Dev-build ICheatBackend resolver: dispatches each cheat call to the Local impl in
    // BuildMode.Steam, else the Remote impl. Mirrors MailBackendResolverForDev /
    // FleetBackendResolverForDev — the only cross-mode variance is which impl is bound, and the
    // cheat console commands inject only ICheatBackend.
    //
    // Gated FS1_INCLUDE_LOCALBACKEND && (UNITY_EDITOR || DEVELOPMENT_BUILD): the intersection of
    // the LocalBackend gate and ICheatBackend's own dev-only gate, so no cheat resolver ships in
    // release. Unlike the Mail/Fleet/Facility triads, LocalCheatBackend is NOT a status loader —
    // it has no login-time load — so it is registered AsSelf only and injected here.
    public sealed class CheatBackendResolverForDev : ICheatBackend
    {
        private readonly IReadOnlyBuildModeState buildMode;
        private readonly RemoteCheatBackend remote;
        private readonly LocalCheatBackend local;

        public CheatBackendResolverForDev(
            IReadOnlyBuildModeState buildMode, RemoteCheatBackend remote, LocalCheatBackend local)
        {
            this.buildMode = buildMode;
            this.remote = remote;
            this.local = local;
        }

        private ICheatBackend Active =>
            buildMode.Current == BuildMode.Steam ? (ICheatBackend)local : remote;

        public UniTask<NetworkResponse<CheatItem>> CheatItemAsync(
            ItemNo no, long amount, int lv = 0,
            Action<CheatItem> onSuccess = null,
            Action<Proto> onError = null)
            => Active.CheatItemAsync(no, amount, lv, onSuccess, onError);

        public UniTask<NetworkResponse<CheatNewUniqueItem>> CheatNewUniqueItemAsync(
            ItemNo no,
            Action<CheatNewUniqueItem> onSuccess = null,
            Action<Proto> onError = null)
            => Active.CheatNewUniqueItemAsync(no, onSuccess, onError);

        public UniTask<NetworkResponse<CheatDelUniqueItem>> CheatDelUniqueItemAsync(
            ItemId id,
            Action<CheatDelUniqueItem> onSuccess = null,
            Action<Proto> onError = null)
            => Active.CheatDelUniqueItemAsync(id, onSuccess, onError);

        public UniTask<NetworkResponse<CheatMail>> CheatMailAsync(
            MailNo cmsId, string title, string body, string attachment, int expirationSec,
            Action<CheatMail> onSuccess = null,
            Action<Proto> onError = null)
            => Active.CheatMailAsync(cmsId, title, body, attachment, expirationSec,
                onSuccess, onError);

        public UniTask<NetworkResponse<CheatMail>> CheatPendingMailAsync(
            MailNo cmsId, string title, string body, string attachment, int expirationSec,
            Action<CheatMail> onSuccess = null,
            Action<Proto> onError = null)
            => Active.CheatPendingMailAsync(cmsId, title, body, attachment, expirationSec,
                onSuccess, onError);

        public UniTask<NetworkResponse<CheatMainQuestGoTo>> CheatMainQuestGoToAsync(
            MainQuestNo mainQuestNo,
            Action<CheatMainQuestGoTo> onSuccess = null,
            Action<Proto> onError = null)
            => Active.CheatMainQuestGoToAsync(mainQuestNo, onSuccess, onError);

        public UniTask<NetworkResponse<CheatStorageLevel>> CheatStorageLevelAsync(
            int level,
            Action<CheatStorageLevel> onSuccess = null,
            Action<Proto> onError = null)
            => Active.CheatStorageLevelAsync(level, onSuccess, onError);

        public UniTask<NetworkResponse<CheatFacilityProducingStart>> CheatFacilityProducingStartAsync(
            FacilityId facilityId, int elapsedSec,
            Action<CheatFacilityProducingStart> onSuccess = null,
            Action<Proto> onError = null)
            => Active.CheatFacilityProducingStartAsync(facilityId, elapsedSec, onSuccess, onError);
    }
}
#endif
