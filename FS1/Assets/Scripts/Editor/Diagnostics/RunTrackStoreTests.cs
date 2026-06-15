using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Models;
using FS1.Network;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.Network.L2C;
using FS1.Network.Errors;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // TrackStore (순수 캐시) 의 동작 검증 — TrackStatus 수신/전체 교체/세션 만료 클리어/
    // 구독 해제. RunItemStoreBusinessTests 의 StubLobbyClient 패턴.
    //
    // 실행: "FS1/Test/Run TrackStore Tests"
    public static class RunTrackStoreTests
    {
        [MenuItem("FS1/Test/Run TrackStore Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== TrackStore 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            Run("TrackStatus 수신: MainQuest/PlayTracks/DailyResetTimer 노출 + Loaded 발화",
                TestIngest, ref passed, ref failed);
            Run("TrackStatus 재수신: 전체 스냅샷 교체 (이전 play track 미보존)",
                TestFullReplace, ref passed, ref failed);
            Run("PlayTracks null → 빈 리스트로 노출",
                TestNullPlayTracks, ref passed, ref failed);
            Run("세션 만료 → 캐시 클리어",
                TestSessionExpiredClears, ref passed, ref failed);
            Run("Dispose → 구독 해제 (이후 publish 무시)",
                TestDisposeUnsubscribes, ref passed, ref failed);
            Run("State 노출: status 의 quest_state 가 그대로 노출 + MainQuestChanged 발화",
                TestStateExposure, ref passed, ref failed);
            Run("Accept ingest: 스냅샷 교체 (ready→in_progress) + MainQuestChanged 발화",
                TestAcceptIngest, ref passed, ref failed);
            Run("Reward ingest(전진): No/Count/State 교체 (응답 State = 새 퀘스트 연출 게이트)",
                TestRewardIngestAdvance, ref passed, ref failed);
            Run("Reward ingest(마지막): Rewarded=true 로 머무름",
                TestRewardIngestFinal, ref passed, ref failed);

            Debug.Log($"=== TrackStore 테스트 완료: {passed} passed, {failed} failed ===");
        }

        private static void Run(string name, Action body, ref int passed, ref int failed)
        {
            try
            {
                body();
                passed++;
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }

        // --- helpers ---

        private static (NetworkEventBus bus, TrackStore store, StubLobbyClient lobby) NewStore()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            var store = new TrackStore(bus, lobby);
            return (bus, store, lobby);
        }

        private static TrackStatus MkStatus(
            int questNo, int count, bool rewarded, int dailyResetTimer,
            params (string Key, int Value)[] tracks)
        {
            var playTracks = new List<PlayTrack>();
            foreach ((string key, int value) in tracks)
            {
                playTracks.Add(new PlayTrack { Key = key, Value = value });
            }
            return new TrackStatus
            {
                MainQuest = new MainQuest
                {
                    No = new MainQuestNo(questNo),
                    Count = count,
                    Rewarded = rewarded,
                },
                PlayTracks = playTracks,
                DailyResetTimer = dailyResetTimer,
                RegServer = new RegServer(),
            };
        }

        // --- tests ---

        private static void TestIngest()
        {
            (NetworkEventBus bus, TrackStore store, _) = NewStore();
            bool loadedFired = false;
            store.Loaded += () => loadedFired = true;

            bus.Publish(MkStatus(1, 3, false, 777, ("2:100:0", 5)));

            if (store.MainQuest == null || store.MainQuest.No.Value != 1 ||
                store.MainQuest.Count != 3 || store.MainQuest.Rewarded)
            {
                throw new Exception($"main quest mismatch: {store.MainQuest?.No.Value}/" +
                    $"{store.MainQuest?.Count}/{store.MainQuest?.Rewarded}");
            }
            if (store.PlayTracks.Count != 1 || store.PlayTracks[0].Key != "2:100:0" ||
                store.PlayTracks[0].Value != 5)
            {
                throw new Exception("play tracks mismatch");
            }
            if (store.DailyResetTimer != 777)
            {
                throw new Exception($"daily reset timer mismatch: {store.DailyResetTimer}");
            }
            if (!loadedFired)
            {
                throw new Exception("Loaded event did not fire");
            }
            store.Dispose();
        }

        private static void TestFullReplace()
        {
            (NetworkEventBus bus, TrackStore store, _) = NewStore();
            bus.Publish(MkStatus(1, 3, false, 100, ("2:100:0", 5)));
            bus.Publish(MkStatus(2, 0, true, 200, ("2:200:0", 7)));

            if (store.MainQuest.No.Value != 2 || store.MainQuest.Count != 0 ||
                !store.MainQuest.Rewarded)
            {
                throw new Exception("second status should replace main quest");
            }
            // status 는 전체 스냅샷 — 이전 키가 남으면 안 된다
            if (store.PlayTracks.Count != 1 || store.PlayTracks[0].Key != "2:200:0")
            {
                throw new Exception("play tracks should be fully replaced");
            }
            store.Dispose();
        }

        private static void TestNullPlayTracks()
        {
            (NetworkEventBus bus, TrackStore store, _) = NewStore();
            var status = MkStatus(1, 0, false, 1);
            status.PlayTracks = null;
            bus.Publish(status);

            if (store.PlayTracks == null || store.PlayTracks.Count != 0)
            {
                throw new Exception("null PlayTracks should expose an empty list");
            }
            store.Dispose();
        }

        private static void TestSessionExpiredClears()
        {
            (NetworkEventBus bus, TrackStore store, StubLobbyClient lobby) = NewStore();
            bus.Publish(MkStatus(1, 3, false, 100, ("2:100:0", 5)));

            lobby.RaiseOnSessionExpired();

            if (store.MainQuest != null || store.PlayTracks.Count != 0 ||
                store.DailyResetTimer != 0)
            {
                throw new Exception("session expiry should clear the cache");
            }
            store.Dispose();
        }

        private static void TestDisposeUnsubscribes()
        {
            (NetworkEventBus bus, TrackStore store, _) = NewStore();
            store.Dispose();

            bus.Publish(MkStatus(1, 3, false, 100));

            if (store.MainQuest != null)
            {
                throw new Exception("publish after Dispose should not mutate the store");
            }
        }

        private static void TestStateExposure()
        {
            (NetworkEventBus bus, TrackStore store, _) = NewStore();
            bool changedFired = false;
            store.MainQuestChanged += () => changedFired = true;

            TrackStatus status = MkStatus(1, 0, false, 1);
            status.MainQuest.State = EQuestState.InProgress;
            bus.Publish(status);

            if (store.MainQuest.State != EQuestState.InProgress)
            {
                throw new Exception($"state mismatch: {store.MainQuest.State}");
            }
            if (!changedFired)
            {
                throw new Exception("MainQuestChanged did not fire on status ingest");
            }
            store.Dispose();
        }

        private static void TestAcceptIngest()
        {
            (NetworkEventBus bus, TrackStore store, _) = NewStore();
            TrackStatus status = MkStatus(1, 2, false, 1);
            status.MainQuest.State = EQuestState.Ready;
            bus.Publish(status);

            bool changedFired = false;
            store.MainQuestChanged += () => changedFired = true;

            // accept 응답 = 전이 후 스냅샷 (count 보존, state in_progress).
            bus.Publish(new TrackMainQuestAccept
            {
                MainQuest = new MainQuest
                {
                    No = new MainQuestNo(1),
                    Count = 2,
                    Rewarded = false,
                    State = EQuestState.InProgress,
                },
            });

            if (store.MainQuest.No.Value != 1 || store.MainQuest.Count != 2 ||
                store.MainQuest.State != EQuestState.InProgress)
            {
                throw new Exception($"accept ingest mismatch: {store.MainQuest.No.Value}/" +
                    $"{store.MainQuest.Count}/{store.MainQuest.State}");
            }
            if (!changedFired)
            {
                throw new Exception("MainQuestChanged did not fire on accept ingest");
            }
            store.Dispose();
        }

        private static void TestRewardIngestAdvance()
        {
            (NetworkEventBus bus, TrackStore store, _) = NewStore();
            TrackStatus status = MkStatus(1, 5, false, 1);
            status.MainQuest.State = EQuestState.InProgress;
            bus.Publish(status);

            bus.Publish(new TrackMainQuestReward
            {
                NewMainQuestNo = new MainQuestNo(2),
                Rewarded = false,
                State = EQuestState.Ready, // 새 퀘스트의 연출 게이트
                ItemDiff = new List<Item>(),
            });

            if (store.MainQuest.No.Value != 2 || store.MainQuest.Count != 0 ||
                store.MainQuest.Rewarded || store.MainQuest.State != EQuestState.Ready)
            {
                throw new Exception($"reward advance mismatch: {store.MainQuest.No.Value}/" +
                    $"{store.MainQuest.Count}/{store.MainQuest.Rewarded}/{store.MainQuest.State}");
            }
            store.Dispose();
        }

        private static void TestRewardIngestFinal()
        {
            (NetworkEventBus bus, TrackStore store, _) = NewStore();
            TrackStatus status = MkStatus(2, 5, false, 1);
            status.MainQuest.State = EQuestState.InProgress;
            bus.Publish(status);

            bus.Publish(new TrackMainQuestReward
            {
                NewMainQuestNo = new MainQuestNo(2),
                Rewarded = true,
                ItemDiff = new List<Item>(),
            });

            if (store.MainQuest.No.Value != 2 || !store.MainQuest.Rewarded)
            {
                throw new Exception($"final reward mismatch: {store.MainQuest.No.Value}/" +
                    $"{store.MainQuest.Rewarded}");
            }
            store.Dispose();
        }

        // --- stub ---

        private sealed class StubLobbyClient : ILobbyClient
        {
            public NetworkSession Session => null;
            public event Action OnSessionExpired;
            public event Action<string> OnNetworkError;
            public event Action<Proto> OnServerError;

            public void RaiseOnSessionExpired() => OnSessionExpired?.Invoke();
            private void _UnusedTouch() { OnNetworkError?.Invoke(""); OnServerError?.Invoke(null); }

            public void On<T>(Action<T> handler) { }
            public void Off<T>(Action<T> handler) { }

            public UniTask<NetworkResponse<Login>> ReqDevLogin(string a, string p, Action<Login> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<Pong>> ReqPing() => throw new NotImplementedException();
            public UniTask<NetworkResponse<ItemStatus>> ReqItemStatus(Action<ItemStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityStatus>> ReqFacilityStatus(Action<FacilityStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityKeep>> ReqFacilityKeep(FacilityId id, Action<FacilityKeep> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityMove>> ReqFacilityMove(FacilityId id, int x, int y, int dir, Action<FacilityMove> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityBuy>> ReqFacilityBuy(FacilityNo no, Action<FacilityBuy> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityLevelUpStorage>> ReqFacilityLevelUpStorage(FacilityId id, Action<FacilityLevelUpStorage> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatStorageLevel>> ReqCheatStorageLevel(int level, Action<CheatStorageLevel> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatFacilityProducingStart>> ReqCheatFacilityProducingStart(FacilityId id, int elapsedSec, Action<CheatFacilityProducingStart> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CrewStatus>> ReqCrewStatus(Action<CrewStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FleetStatus>> ReqFleetStatus(Action<FleetStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FleetTarget>> ReqFleetTarget(int tx, int ty, Action<FleetTarget> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FleetPath>> ReqFleetPath(DefaultFleetNo idx, Action<FleetPath> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FleetArrive>> ReqFleetArrive(Action<FleetArrive> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityAssignCrew>> ReqFacilityAssignCrew(FacilityId id, CrewNo crewNo, Action<FacilityAssignCrew> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityChangeProduction>> ReqFacilityChangeProduction(FacilityId id, ProductionNo productionNo, Action<FacilityChangeProduction> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityAddProducedCount>> ReqFacilityAddProducedCount(FacilityId id, Action<FacilityAddProducedCount> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityGetProducedItems>> ReqFacilityGetProducedItems(FacilityId id, Action<FacilityGetProducedItems> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityGetAllProducedItems>> ReqFacilityGetAllProducedItems(Action<FacilityGetAllProducedItems> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FleetAssignCrew>> ReqFleetAssignCrew(ShipId shipId, List<CrewNo> crewNos, Action<FleetAssignCrew> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatItem>> ReqCheatItem(ItemNo no, long amt, int lv = 0, Action<CheatItem> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatNewUniqueItem>> ReqCheatNewUniqueItem(ItemNo no, Action<CheatNewUniqueItem> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<RegisterChat>> ReqRegisterChat(Action<RegisterChat> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<MailStatus>> ReqMailStatus(Action<MailStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TrackStatus>> ReqTrackStatus(Action<TrackStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TrackMainQuestAccept>> ReqTrackMainQuestAccept(MainQuestNo mainQuestNo, Action<TrackMainQuestAccept> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TrackMainQuestReward>> ReqTrackMainQuestReward(Action<TrackMainQuestReward> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatMainQuestGoTo>> ReqCheatMainQuestGoTo(MainQuestNo no, Action<CheatMainQuestGoTo> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<MailRead>> ReqMailRead(List<MailId> ids, Action<MailRead> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<MailReceive>> ReqMailReceive(MailId id, Action<MailReceive> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<MailReceiveAll>> ReqMailReceiveAll(Action<MailReceiveAll> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<PrologueCompleted>> ReqPrologueCompleted(Action<PrologueCompleted> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<MailDelete>> ReqMailDelete(List<MailId> ids, Action<MailDelete> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatMail>> ReqCheatMail(MailNo cmsId, string title, string body, string attachment, int expirationSec, Action<CheatMail> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatMail>> ReqCheatPendingMail(MailNo cmsId, string title, string body, string attachment, int expirationSec, Action<CheatMail> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
        }
    }
}
