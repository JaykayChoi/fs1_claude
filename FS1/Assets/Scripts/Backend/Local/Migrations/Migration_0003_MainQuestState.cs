#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #3 — main_quests.state column, the localbackend mirror of the server's
    // `main_quests.state` (quest_state enum: 0=ready 시작 대화 미시청, 1=in_progress 수락
    // 완료; complete/rewarded 값은 메인 퀘스트에서 미사용 — rewarded 컬럼이 전체 완료
    // 플래그를 유지한다).
    //
    // DEFAULT 0 (ready) — 자연 기본값. PrevStartDialogueNo==0 퀘스트는 "ready 일 수
    // 없다"는 불변식을 LocalTrackBackend 가 로드 시 메모리 정규화로 보장한다 (서버
    // RefreshMainQuest 미러) — 백필 행·CMS 의 Prev 값 변경·모순 기록을 전부 자가 치유.
    // 행이 없는(lazy) 유저도 같은 규칙으로 메모리 파생한다.
    public sealed class Migration_0003_MainQuestState : ISaveMigration
    {
        public string Id => "20260607130000-main_quest_state";

        public string Up =>
            @"ALTER TABLE main_quests ADD COLUMN state INTEGER NOT NULL DEFAULT 0;";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            @"ALTER TABLE main_quests DROP COLUMN state;";
    }
}
#endif
