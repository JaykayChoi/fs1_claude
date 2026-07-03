#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Network;

namespace FS1.Backend.Local
{
    // Track 도메인의 in-memory 권위 모델 — lobbyd `genv.FTrack` 의 localbackend 미러
    // (LOCALBACKEND.md §3/§4 Layer 2). 치트 관련 수치(퀘스트 카운트, play track 누적값,
    // 보상 게이트)는 Secure* 로 감싼다; mainQuestNo 는 식별자라 plain.
    //
    // rowless(lazy) 표현: mainQuestNo == 0 → "DB 행 없음" = 메모리 기본값(CMS 첫 퀘스트,
    // count 0, rewarded false)으로 동작한다 (go 서버 R1 lazy 규칙 미러 — status 는 INSERT 하지
    // 않고 첫 적립 upsert 가 최초 DB 기록).
    public sealed class LocalTrackModel
    {
        private readonly Dictionary<string, SecureInt> playTracks =
            new Dictionary<string, SecureInt>();

        // 0 = rowless (CMS 첫 퀘스트로 해석). 퀘스트 식별자 — plain.
        public int MainQuestNo { get; private set; }

        private SecureLong count;

        // 보상 게이트(치트 관련 상태) — SecureInt 0/1.
        private SecureInt rewarded;

        // 연출 게이트 — quest_state (0=ready 시작 대화 미시청, 1=in_progress 수락 완료).
        // 게이트 상태이므로 SecureInt. rowless(lazy) 유저는 LocalTrackBackend 가
        // PrevStartDialogueNo 규칙으로 파생한 값을 LoadFrom 에 넘긴다.
        private SecureInt state;

        internal SaveId? LoadedForSaveId { get; private set; }

        public long Count => (long)count;

        public bool Rewarded => (int)rewarded != 0;

        public EQuestState State => (EQuestState)(int)state;

        // 활성 세이브의 행으로 전체 교체 (clear-then-load). row == null = rowless lazy —
        // 그 경우 state 는 호출측(backend)이 부여 규칙으로 파생한 rowlessDerivedState 를 쓴다.
        public void LoadFrom(
            MainQuestStateRow row, IReadOnlyDictionary<string, long> tracks,
            EQuestState rowlessDerivedState, SaveId loadedForSaveId)
        {
            MainQuestNo = row != null ? row.MainQuestNo : 0;
            count = (SecureLong)(row != null ? row.Count : 0L);
            rewarded = (SecureInt)(row != null && row.Rewarded != 0 ? 1 : 0);
            state = (SecureInt)(row != null ? row.State : (int)rowlessDerivedState);

            playTracks.Clear();
            if (tracks != null)
            {
                foreach (KeyValuePair<string, long> kv in tracks)
                {
                    playTracks[kv.Key] = (SecureInt)(int)kv.Value;
                }
            }

            LoadedForSaveId = loadedForSaveId;
        }

        // 적립 계산(TrackAccumulator)의 입력으로 쓸 plain 스냅샷.
        public Dictionary<string, long> ToPlainPlayTracks()
        {
            var plain = new Dictionary<string, long>(playTracks.Count);
            foreach (KeyValuePair<string, SecureInt> kv in playTracks)
            {
                plain[kv.Key] = (int)kv.Value;
            }
            return plain;
        }

        // 커밋 후 미러 (mutate-after-commit 규칙) — DB 에 쓴 것과 같은 값으로 갱신.
        // 적립은 state 를 절대 바꾸지 않는다 (ready 에서도 누적, go 서버 R2 미러).
        internal void ApplyAccumulation(TrackAccumulationResult result)
        {
            if (result.MainQuestChanged)
            {
                MainQuestNo = result.MainQuestNo;
                count = (SecureLong)result.NewMainQuestCount;
            }
            foreach (KeyValuePair<string, long> kv in result.PlayTrackNewValues)
            {
                playTracks[kv.Key] = (SecureInt)(int)kv.Value;
            }
        }

        // accept(ready → in_progress) 커밋 후 미러.
        internal void ApplyAccept()
        {
            state = (SecureInt)(int)EQuestState.InProgress;
        }

        // 보상 커밋 후 미러 — go 서버 RewardMainQuest 의 메모리 갱신과 동일한 효과를
        // 한 번에 적용한다 (다음 퀘스트 진행 + 부여 규칙 state, 또는 마지막 퀘스트
        // rewarded 유지).
        internal void ApplyReward(int newQuestNo, long newCount, EQuestState newState,
            bool newRewarded)
        {
            MainQuestNo = newQuestNo;
            count = (SecureLong)newCount;
            state = (SecureInt)(int)newState;
            rewarded = (SecureInt)(newRewarded ? 1 : 0);
        }

        // cheat goto 커밋 후 미러 — 지정 퀘스트의 미보상 상태로 점프 (count 0,
        // rewarded false, 부여 규칙 state; go 서버 cheat 핸들러의 메모리 동기화와 동일).
        internal void ApplyGoTo(int questNo, EQuestState newState)
        {
            MainQuestNo = questNo;
            count = (SecureLong)0L;
            state = (SecureInt)(int)newState;
            rewarded = (SecureInt)0;
        }

        // 로드 시 self-heal — 저장된 quest no 가 CMS 에서 사라진 경우(행 삭제) 첫 퀘스트로
        // 되돌린다. go 서버 RefreshMainQuest 의 nil-Row 기본값과 동일하게 count/rewarded 는
        // 유지하되, state 는 새 퀘스트의 부여 규칙으로 재파생한다 (메모리 보정만;
        // 영속화는 다음 적립/보상 upsert 가 담당).
        internal void HealStaleQuestNo(int firstQuestNo, EQuestState derivedState)
        {
            MainQuestNo = firstQuestNo;
            state = (SecureInt)(int)derivedState;
        }

        // UsePlayTrack 퀘스트의 보상 검증용 — 키의 현재 누적값 (없으면 0).
        internal long PlayTrackValue(string key)
        {
            return playTracks.TryGetValue(key, out SecureInt v) ? (int)v : 0;
        }

        // L2C MainQuest DTO — Secure* 를 plain 으로 풀어 emit (모델은 Secure 보유, DTO 는
        // plain — Store 불변 규칙). rowless 면 첫 퀘스트(최소 No)의 기본값.
        // questRows: CMS MainQuest 전체 행 (LocalTrackBackend 가 구체화해 전달 — fake 행
        // 주입 테스트 seam, TrackAccumulator 와 동일한 이유).
        public MainQuest ToMainQuestDto(IReadOnlyList<CmsMainQuestRow> questRows)
        {
            int no = MainQuestNo;
            if (no <= 0)
            {
                CmsMainQuestRow first = null;
                foreach (CmsMainQuestRow row in questRows)
                {
                    if (first == null || row.No < first.No)
                    {
                        first = row;
                    }
                }
                no = first != null ? first.No : 0;
            }

            // FS1.Cms. 한정: 이 클래스의 MainQuestNo 프로퍼티가 타입명을 가리므로
            // 래퍼 타입은 풀네임으로 캐스팅한다.
            return new MainQuest
            {
                No = (FS1.Cms.MainQuestNo)no,
                Count = (int)Count,
                Rewarded = Rewarded,
                State = State,
            };
        }

        public List<PlayTrack> ToPlayTrackDtos()
        {
            var ret = new List<PlayTrack>(playTracks.Count);
            foreach (KeyValuePair<string, SecureInt> kv in playTracks)
            {
                ret.Add(new PlayTrack { Key = kv.Key, Value = (int)kv.Value });
            }
            return ret;
        }
    }
}
#endif
