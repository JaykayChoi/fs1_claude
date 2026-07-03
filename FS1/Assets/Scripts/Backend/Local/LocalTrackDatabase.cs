#if FS1_INCLUDE_LOCALBACKEND
using Cysharp.Threading.Tasks;
using SQLite;

namespace FS1.Backend.Local
{
    // Track 도메인 DB 레이어 (도메인 2-클래스 분리의 DB 절반; LocalItemDatabase 패턴).
    // 읽기: main_quests 단일 행(없으면 null) + play_tracks JSON(없으면 null).
    // 쓰기: 자체 tx 가 없다 — 적립은 항상 지급한 도메인의 tx 안에서 일어나야 하므로
    // (R2 localbackend 변형: same-tx), conn 을 받는 UpsertInTransaction 정적 프리미티브만
    // 제공하고 Mail/Item(cheat)/Facility DB 의 tx 람다가 마지막 단계로 호출한다
    // (락 순서 미러: items/mails/facilities < main_quests < play_tracks — GO_RULE.md).
    public interface ILocalTrackDatabase
    {
        // 활성 세이브의 main_quests 행. 행이 없으면 null (lazy — 메모리 기본값은 호출측).
        UniTask<MainQuestStateRow> GetActiveSaveMainQuestRowAsync();

        // 활성 세이브의 play_tracks JSON ("{...}"). 행이 없으면 null.
        UniTask<string> GetActiveSavePlayTracksJsonAsync();

        // track 행만 단독 upsert 하는 자체 tx (cheat goto / 로더의 R10 advance 영속화 —
        // 지급 도메인 tx 에 끼는 적립과 달리 track 단독 쓰기다). tx-owning.
        UniTask UpsertAsync(long userId, TrackUpsertData data);

        // 보상 수령을 ONE tx 로 영속화 (go 서버 wdb.SaveMainQuestReward 미러):
        // 보상 아이템 grant (itemDb.GrantAttachments, 이 conn 위에서) + main_quests upsert.
        // 락 순서 미러: items < main_quests. granted 아이템들의 POST-STATE 반환. tx-owning.
        UniTask<System.Collections.Generic.List<ItemRow>> SaveRewardAsync(
            long userId,
            System.Collections.Generic.IReadOnlyDictionary<int, long> grants,
            TrackUpsertData upsert,
            FS1.Cms.ICmsProvider cms);
    }

    public sealed class LocalTrackDatabase : ILocalTrackDatabase
    {
        private readonly LocalBackend backend;

        // 보상 grant 를 같은 tx 에서 실행하기 위한 items DB 레이어 (LocalMailDatabase 의
        // itemDb 와 같은 DB→DB edge — items SQL 은 items DB 가 소유).
        private readonly ILocalItemDatabase itemDb;

        public LocalTrackDatabase(LocalBackend backend, ILocalItemDatabase itemDb)
        {
            this.backend = backend;
            this.itemDb = itemDb;
        }

        public async UniTask UpsertAsync(long userId, TrackUpsertData data)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                UpsertInTransaction(conn, userId, data);
            });
        }

        public async UniTask<System.Collections.Generic.List<ItemRow>> SaveRewardAsync(
            long userId,
            System.Collections.Generic.IReadOnlyDictionary<int, long> grants,
            TrackUpsertData upsert,
            FS1.Cms.ICmsProvider cms)
        {
            System.Collections.Generic.List<ItemRow> granted = null;
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // 락 순서: items < main_quests (GO_RULE 미러).
                granted = itemDb.GrantAttachments(conn, userId, grants, cms);
                UpsertInTransaction(conn, userId, upsert);
            });
            return granted;
        }

        public async UniTask<MainQuestStateRow> GetActiveSaveMainQuestRowAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return null;
            }

            var rows = await backend.Db.QueryAsync<MainQuestStateRow>(
                "SELECT user_id, main_quest_no, count, state, rewarded " +
                "FROM main_quests WHERE user_id = ?",
                backend.ActiveSaveId.Value.Value);
            return rows.Count > 0 ? rows[0] : null;
        }

        public async UniTask<string> GetActiveSavePlayTracksJsonAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return null;
            }

            var rows = await backend.Db.QueryAsync<PlayTracksRow>(
                "SELECT user_id, data FROM play_tracks WHERE user_id = ?",
                backend.ActiveSaveId.Value.Value);
            return rows.Count > 0 ? rows[0].Data : null;
        }

        // 호출측 tx(conn) 안에서 track 행을 upsert 한다 — 동기 conn.* 만 사용
        // (RunInTransactionAsync 람다 내부 규칙). data == null 또는 변경 없음이면 no-op.
        // 도메인 tx 의 자기 테이블 쓰기 뒤(= 락 순서 마지막)에 호출할 것.
        public static void UpsertInTransaction(
            SQLiteConnection conn, long userId, TrackUpsertData data)
        {
            if (data == null)
            {
                return;
            }

            if (data.HasMainQuest)
            {
                // 진행 적립의 upsert — go 서버 saveMainQuestBatch 미러. rewarded 는 진행
                // 저장 경로에선 항상 현재 상태 그대로 기록된다. state 도 호출측이 넘긴
                // 현재 메모리 state 그대로 — 적립은 state 를 절대 바꾸지 않으며(R2),
                // rowless 유저의 최초 INSERT 가 이 경로일 때 파생 state 가 함께 기록된다.
                conn.Execute(
                    "INSERT INTO main_quests (user_id, main_quest_no, count, state, rewarded) " +
                    "VALUES (?, ?, ?, ?, ?) " +
                    "ON CONFLICT(user_id) DO UPDATE SET " +
                    "main_quest_no = excluded.main_quest_no, " +
                    "count = excluded.count, state = excluded.state, " +
                    "rewarded = excluded.rewarded",
                    userId, data.MainQuestNo, data.MainQuestCount, data.State,
                    data.Rewarded ? 1 : 0);
            }

            if (data.PlayTracksJson != null)
            {
                conn.Execute(
                    "INSERT INTO play_tracks (user_id, data) VALUES (?, ?) " +
                    "ON CONFLICT(user_id) DO UPDATE SET data = excluded.data",
                    userId, data.PlayTracksJson);
            }
        }
    }

    // main_quests 행 POCO (sqlite-net 매핑용 settable 클래스 — ItemRow 패턴).
    // CMS 의 CmsMainQuestRow(정적 데이터)와 다른, 유저별 진행 상태 행이다.
    public sealed class MainQuestStateRow
    {
        [Column("user_id")]
        public long UserId { get; set; }

        [Column("main_quest_no")]
        public int MainQuestNo { get; set; }

        [Column("count")]
        public long Count { get; set; }

        // quest_state (0=ready, 1=in_progress) — 연출 게이트. PrevStartDialogueNo==0
        // 퀘스트는 로드 시 메모리 정규화로 in_progress 가 된다 (backend 미러 규칙).
        [Column("state")]
        public int State { get; set; }

        [Column("rewarded")]
        public int Rewarded { get; set; }
    }

    // play_tracks 행 POCO — data 한 컬럼(JSON)뿐이라 내부 전용.
    public sealed class PlayTracksRow
    {
        [Column("user_id")]
        public long UserId { get; set; }

        [Column("data")]
        public string Data { get; set; }
    }

    // 도메인 tx 에 끼워 넣을 track upsert 데이터 — TrackAccumulationResult 로부터
    // LocalTrackBackend.PrepareGetItemAccumulation 이 빌드한다 (적립 없음 → null 반환,
    // 도메인 DB 는 null 을 no-op 으로 처리).
    public sealed class TrackUpsertData
    {
        public bool HasMainQuest;
        public int MainQuestNo;
        public long MainQuestCount;

        // quest_state int (EQuestState) — 호출측의 현재/파생 메모리 state 그대로.
        public int State;

        public bool Rewarded;

        // 적립 반영 후의 전체 play_tracks JSON (부분 패치가 아닌 전체 교체 — go 서버의
        // 단일 JSON 컬럼 UpdatePlayTracks 와 동일). null = play track 변경 없음.
        public string PlayTracksJson;
    }
}
#endif
