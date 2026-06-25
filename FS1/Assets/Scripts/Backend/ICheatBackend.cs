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

        // 유일 아이템 인스턴스를 item_id 로 삭제 (서버 /cheat/delUniqueItem 미러 —
        // newUniqueItem 의 역연산). 응답은 삭제된 아이템의 post-state(amount 0) ItemStatus.
        UniTask<NetworkResponse<CheatDelUniqueItem>> CheatDelUniqueItemAsync(
            ItemId id,
            Action<CheatDelUniqueItem> onSuccess = null,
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

        // 생산 중인 시설의 producing_start_unix_sec 를 elapsedSec 만큼 과거로 당겨 그만큼의 생산
        // 시간이 이미 경과한 것처럼 만든다 (서버 /cheat/facilityProducingStart 미러). 실시간
        // 대기 없이 addProducedCount / getProducedItems 플로우를 테스트하는 enabler.
        UniTask<NetworkResponse<CheatFacilityProducingStart>> CheatFacilityProducingStartAsync(
            FacilityId facilityId, int elapsedSec,
            Action<CheatFacilityProducingStart> onSuccess = null,
            Action<Proto> onError = null);
    }
}
#endif
