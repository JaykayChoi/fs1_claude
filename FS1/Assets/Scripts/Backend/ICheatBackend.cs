#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend
{
    // Domain port for the dev-only cheat console commands. Gated to editor/dev
    // builds exactly like the console itself, so no cheat-backend code ships in
    // release. Mirrors ILobbyClient 1:1.
    public interface ICheatBackend
    {
        UniTask<NetworkResponse<CheatItem>> CheatItemAsync(
            ItemNo no, long amount, int lv = 0,
            Action<CheatItem> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<CheatNewUniqueItem>> CheatNewUniqueItemAsync(
            ItemNo no,
            Action<CheatNewUniqueItem> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<CheatMail>> CheatMailAsync(
            MailNo cmsId, string title, string body, string attachment, int expirationSec,
            Action<CheatMail> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<CheatMail>> CheatPendingMailAsync(
            MailNo cmsId, string title, string body, string attachment, int expirationSec,
            Action<CheatMail> onSuccess = null,
            Action<Proto> onError = null);

        // 지정한 메인 퀘스트의 미보상 상태로 점프 (서버 /cheat/mainQuestGoTo 미러 —
        // 보상 플로우 테스트의 enabler).
        UniTask<NetworkResponse<CheatMainQuestGoTo>> CheatMainQuestGoToAsync(
            MainQuestNo mainQuestNo,
            Action<CheatMainQuestGoTo> onSuccess = null,
            Action<Proto> onError = null);

        // 사용자의 스토리지 시설 레벨을 직접 지정 (서버 /cheat/storageLevel 미러 — 재료
        // 비용/언락 게이트 없는 dev 치트). 레벨 게이트/용량 테스트의 enabler.
        UniTask<NetworkResponse<CheatStorageLevel>> CheatStorageLevelAsync(
            int level,
            Action<CheatStorageLevel> onSuccess = null,
            Action<Proto> onError = null);
    }
}
#endif
