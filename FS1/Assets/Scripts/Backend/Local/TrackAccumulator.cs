#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using FS1.Cms;

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/world/wtrack/track.go#AccumulateToDiff — change both sides
    // GetItem 적립의 순수 계산기 — go 서버 wtrack(accumulateToMainQuestDiff +
    // accumulateToPlayTrackDiff)의 localbackend 미러. DB/모델/이벤트를 모르는 pure C# 라서
    // Editor 러너가 단독으로 단위 테스트한다. 세 mutation backend(Mail receive/receiveAll,
    // Cheat item, Facility buy)가 공유하는 단일 규칙 소스.
    //
    // go 서버 규칙 (spec Tracking-type semantics):
    //   1. 현재 퀘스트 카운트: TrackingType==GetItem && !UsePlayTrack && !rewarded &&
    //      ConditionValue1==itemNo 일 때 적립, QuestCount 캡.
    //   2. play tracks: UsePlayTrack && 적립형(GetItem) 인 모든 CMS 행의 키 집합 —
    //      미래 퀘스트 포함(사전 적립이 목적). 키 "trackingType:cond1:cond2".
    //      키 집합을 먼저 만들어 중복 (cond1, cond2) 행이 이중 적립되지 않게 한다
    //      (go 서버 buildPlayTrackKeys 의 set 과 동일).
    public static class TrackAccumulator
    {
        public static string PlayTrackKey(ETrackingType trackingType, int cond1, int cond2)
        {
            return $"{(int)trackingType}:{cond1}:{cond2}";
        }

        // grants: itemNo -> 지급 수량(>0). currentPlayTracks: 키 -> 현재 누적값 (plain).
        // questRows: CMS MainQuest 전체 행 (호출측이 ICmsProvider 에서 구체화 — 행 리스트를
        // 직접 받아 fake 행으로 단위 테스트가 가능하다; 현재 CMS 에 GetItem/UsePlayTrack
        // 행이 없어 실데이터만으로는 적립 경로를 검증할 수 없기 때문).
        // currentQuestNo <= 0 (rowless 유저) 은 첫 퀘스트(최소 No)로 대체한다
        // (go 서버 MainQuestArr[0] 기본값의 미러).
        public static TrackAccumulationResult AccumulateGetItems(
            IReadOnlyList<CmsMainQuestRow> questRows,
            int currentQuestNo,
            long currentCount,
            bool rewarded,
            IReadOnlyDictionary<string, long> currentPlayTracks,
            IReadOnlyDictionary<int, long> grants)
        {
            var result = new TrackAccumulationResult();

            CmsMainQuestRow questRow = ResolveQuestRow(questRows, currentQuestNo);

            // 1) 현재 퀘스트 카운트 적립
            if (questRow != null && !rewarded &&
                questRow.TrackingType == ETrackingType.GetItem && !questRow.UsePlayTrack)
            {
                long count = currentCount;
                foreach (KeyValuePair<int, long> grant in grants)
                {
                    if (grant.Value <= 0 || grant.Key != questRow.ConditionValue1)
                    {
                        continue;
                    }
                    if (count >= questRow.QuestCount)
                    {
                        break;
                    }
                    count = Math.Min(count + grant.Value, questRow.QuestCount);
                }

                if (count != currentCount)
                {
                    result.MainQuestChanged = true;
                    result.MainQuestNo = questRow.No;
                    result.NewMainQuestCount = count;
                }
            }

            // 2) play track 사전 적립 — 키 집합을 먼저 빌드 (중복 행 이중 적립 방지)
            var keyConds = new HashSet<(int Cond1, int Cond2)>();
            foreach (CmsMainQuestRow row in questRows)
            {
                if (row.UsePlayTrack && row.TrackingType == ETrackingType.GetItem)
                {
                    keyConds.Add((row.ConditionValue1, row.ConditionValue2));
                }
            }

            foreach ((int cond1, int cond2) in keyConds)
            {
                foreach (KeyValuePair<int, long> grant in grants)
                {
                    // GetItem 조건: cond1 = ItemNo 정확 일치 (go 서버 genv.IsConditionMet)
                    if (grant.Value <= 0 || grant.Key != cond1)
                    {
                        continue;
                    }

                    string key = PlayTrackKey(ETrackingType.GetItem, cond1, cond2);
                    if (!result.PlayTrackNewValues.TryGetValue(key, out long baseValue))
                    {
                        currentPlayTracks.TryGetValue(key, out baseValue);
                    }
                    result.PlayTrackNewValues[key] = baseValue + grant.Value;
                }
            }

            return result;
        }

        // 현재 퀘스트 행 해석: no 가 행 목록에 있으면 그 행, 없으면(rowless/스테일) 최소 No 행.
        private static CmsMainQuestRow ResolveQuestRow(
            IReadOnlyList<CmsMainQuestRow> questRows, int currentQuestNo)
        {
            CmsMainQuestRow first = null;
            for (int i = 0; i < questRows.Count; i++)
            {
                CmsMainQuestRow row = questRows[i];
                if (currentQuestNo > 0 && row.No == currentQuestNo)
                {
                    return row;
                }
                if (first == null || row.No < first.No)
                {
                    first = row;
                }
            }
            return first;
        }
    }

    // 한 번의 지급에 대한 적립 결과. PlayTrackNewValues 는 증가분이 아닌 적립 후의
    // NEW 절대값 (모델 반영과 DB JSON 빌드가 같은 값을 쓰도록).
    public sealed class TrackAccumulationResult
    {
        public bool MainQuestChanged;
        public int MainQuestNo;
        public long NewMainQuestCount;
        public readonly Dictionary<string, long> PlayTrackNewValues =
            new Dictionary<string, long>();

        public bool HasAny => MainQuestChanged || PlayTrackNewValues.Count > 0;
    }
}
#endif
