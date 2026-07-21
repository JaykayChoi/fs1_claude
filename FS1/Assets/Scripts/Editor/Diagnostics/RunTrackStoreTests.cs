using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Models;
using FS1.Models.Application;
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
            Run("TrackDiff: PlayTrack 키 병합(기존 값 교체 + 신규 추가) + ProgressChanged 발화(MainQuestChanged 미발화)",
                TestTrackDiffMergesPlayTracks, ref passed, ref failed);
            Run("TrackDiff: 동일 퀘스트의 누적 Count 갱신 (status 재조회 없이)",
                TestTrackDiffUpdatesQuestCount, ref passed, ref failed);
            Run("TrackDiff: 다른 퀘스트 No 의 diff 는 Count 무시 (활성 퀘스트 보호)",
                TestTrackDiffIgnoresMismatchedQuest, ref passed, ref failed);
            Run("TrackDiff: MainQuest 정체성/State 는 diff 로 변경되지 않음",
                TestTrackDiffDoesNotChangeIdentityOrState, ref passed, ref failed);
            Run("TrackDiff: Dispose 후 publish 무시",
                TestTrackDiffDisposeUnsubscribes, ref passed, ref failed);
            Run("TrackDiff: 빈 diff(PlayTracks 0 + MainQuest null) → no-op (MainQuestChanged 미발화, 상태 불변)",
                TestTrackDiffEmptyNullMainQuestSkips, ref passed, ref failed);
            Run("TrackDiff: 빈 diff(PlayTracks 0 + MainQuest No==0 sentinel) → no-op",
                TestTrackDiffEmptyZeroMainQuestSkips, ref passed, ref failed);

            // --- aggregator (current-state + chaining + single-signal) tests ---
            Run("Aggregator: HasItem current-state → ItemsChanged 시 ActiveQuestProgress 반영 (ProgressChanged 1회, MainQuestChanged 미발화)",
                TestHasItemCurrentStateOnItemsChanged, ref passed, ref failed);
            Run("Aggregator: PlaceFacility current-state → FacilityUpdated 시 배치 수 반영",
                TestPlaceFacilityCurrentStateOnFacilityUpdated, ref passed, ref failed);
            Run("Aggregator: 적립형 TrackDiff → ActiveQuestProgress=Count + ProgressChanged 발화",
                TestAccumulatingProgressViaTrackDiff, ref passed, ref failed);
            Run("Aggregator: 정체성 ingest(status/accept/reward) 는 MainQuestChanged AND ProgressChanged 둘 다 발화",
                TestIdentityChaining, ref passed, ref failed);
            Run("Aggregator: 동일 dispatch 2회 → ActiveQuestProgress 안정 + ProgressChanged 매번 1회",
                TestIdempotentDoubleDispatch, ref passed, ref failed);
            Run("Aggregator: dispatch 당 ProgressChanged 정확히 1회",
                TestExactlyOneProgressChangedPerDispatch, ref passed, ref failed);
            Run("Aggregator: Clear/세션 만료 → ActiveQuestProgress 0 리셋 + ProgressChanged 발화",
                TestClearResetsAndFires, ref passed, ref failed);
            Run("Aggregator: dual ItemDiff+TrackDiff → 적용 순서 무관 동일 ActiveQuestProgress",
                TestDualDiffOrderIndependent, ref passed, ref failed);
            Run("Aggregator: 누적형 dual ItemDiff+TrackDiff → 한 프레임 stale 후 최종 수렴(순서 무관)",
                TestDualDiffAccumulatingOrderIndependent, ref passed, ref failed);
            Run("Aggregator: Production current-state → FacilityUpdated 시 recipe+crew 조건 카운트",
                TestProductionCurrentStateOnFacilityUpdated, ref passed, ref failed);
            Run("Aggregator: ArrivePort current-state → FirstFleet 도착/출발 on FacilityUpdated tick",
                TestArrivePortCurrentState, ref passed, ref failed);
            Run("Aggregator: HasCargo current-state → fleet idx 선택 + FleetCargoChanged",
                TestHasCargoCurrentStateOnFleetCargoChanged, ref passed, ref failed);
            Run("Aggregator: HasItem(facility-type) current-state → FacilityUpdated 시 시설 수 반영",
                TestHasItemFacilityTypeCurrentState, ref passed, ref failed);
            Run("Aggregator: HasItem(crew-type) current-state → 크루 보유 시 1, 미보유 시 0",
                TestHasItemCrewTypeCurrentState, ref passed, ref failed);
            Run("Aggregator: EnterAuction → 거래소 HUD 오픈 시 count 1 래치, 닫아도 유지(0 미하락)",
                TestEnterAuctionLatchOnOpen, ref passed, ref failed);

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

        // Full aggregator bundle: the real TrackStore wired to controllable fakes so
        // current-state tests can drive item amounts / placed facilities / fleet / crew / CMS rows.
        // Returns all six fakes so Production/ArrivePort/HasCargo/HasItem-crew tests can populate
        // FakeFleetStore / FakeCrewStore without a second factory.
        private static (NetworkEventBus bus, TrackStore store, StubLobbyClient lobby,
            FakeItemStore items, FakeFacilityStore facilities, FakeCmsProvider cms,
            FakeFleetStore fleets, FakeCrewStore crews) NewAggregatorFull()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            var items = new FakeItemStore();
            var facilities = new FakeFacilityStore();
            var fleets = new FakeFleetStore();
            var crews = new FakeCrewStore();
            var cms = new FakeCmsProvider();
            var store = new TrackStore(bus, lobby, items, facilities, fleets, crews,
                new FakeAccountStore(), cms, new FakeUiViewState());
            return (bus, store, lobby, items, facilities, cms, fleets, crews);
        }

        // 6-tuple shim used by the existing current-state tests (HasItem / PlaceFacility /
        // accumulating / identity / idempotency / clear / dual-diff). The fleet and crew fakes
        // are discarded via discard patterns — callers that don't need them are unchanged.
        private static (NetworkEventBus bus, TrackStore store, StubLobbyClient lobby,
            FakeItemStore items, FakeFacilityStore facilities, FakeCmsProvider cms) NewAggregator()
        {
            (NetworkEventBus bus, TrackStore store, StubLobbyClient lobby,
                FakeItemStore items, FakeFacilityStore facilities, FakeCmsProvider cms, _, _)
                = NewAggregatorFull();
            return (bus, store, lobby, items, facilities, cms);
        }

        // Legacy 3-tuple shim for tests that don't drive current-state values — they ignore the
        // fakes (no CMS rows registered ⇒ ActiveQuestProgress derivation reads MainQuest.Count).
        private static (NetworkEventBus bus, TrackStore store, StubLobbyClient lobby) NewStore()
        {
            (NetworkEventBus bus, TrackStore store, StubLobbyClient lobby, _, _, _) = NewAggregator();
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

        private static TrackDiffEvent MkDiff(
            (int No, int Count)? mainQuest,
            params (string Key, int Value)[] tracks)
        {
            var playTracks = new List<PlayTrack>();
            foreach ((string key, int value) in tracks)
            {
                playTracks.Add(new PlayTrack { Key = key, Value = value });
            }
            var diff = new TrackDiff { PlayTracks = playTracks };
            if (mainQuest.HasValue)
            {
                diff.MainQuest = new MainQuest
                {
                    No = new MainQuestNo(mainQuest.Value.No),
                    Count = mainQuest.Value.Count,
                };
            }
            return new TrackDiffEvent(diff);
        }

        private static void TestTrackDiffMergesPlayTracks()
        {
            (NetworkEventBus bus, TrackStore store, _) = NewStore();
            bus.Publish(MkStatus(1, 0, false, 0, ("2:100:0", 5), ("3:0:0", 1)));

            // TrackDiff 는 정체성을 바꾸지 않으므로 ProgressChanged 만 발화하고 MainQuestChanged 는
            // 발화하지 않는다 (predialogue 게이트는 MainQuestChanged 에만 걸려 있어야 한다).
            bool progressFired = false;
            bool identityFired = false;
            store.ProgressChanged += () => progressFired = true;
            store.MainQuestChanged += () => identityFired = true;

            // 기존 키 "2:100:0" 값 교체(5→9), 신규 키 "4:0:0" 추가, "3:0:0" 미언급 → 보존.
            bus.Publish(MkDiff(null, ("2:100:0", 9), ("4:0:0", 2)));

            int Val(string key)
            {
                foreach (PlayTrack pt in store.PlayTracks)
                {
                    if (pt.Key == key)
                    {
                        return pt.Value;
                    }
                }
                return -1;
            }

            if (Val("2:100:0") != 9)
            {
                throw new Exception($"existing key not replaced: {Val("2:100:0")}");
            }
            if (Val("4:0:0") != 2)
            {
                throw new Exception($"new key not appended: {Val("4:0:0")}");
            }
            if (Val("3:0:0") != 1)
            {
                throw new Exception($"untouched key not preserved: {Val("3:0:0")}");
            }
            if (store.PlayTracks.Count != 3)
            {
                throw new Exception($"play track count mismatch: {store.PlayTracks.Count}");
            }
            if (!progressFired)
            {
                throw new Exception("ProgressChanged did not fire on TrackDiff");
            }
            if (identityFired)
            {
                throw new Exception("MainQuestChanged must NOT fire on TrackDiff (identity unchanged)");
            }
            store.Dispose();
        }

        private static void TestTrackDiffUpdatesQuestCount()
        {
            (NetworkEventBus bus, TrackStore store, _) = NewStore();
            TrackStatus status = MkStatus(7, 2, false, 0);
            status.MainQuest.State = EQuestState.InProgress;
            bus.Publish(status);

            // 같은 퀘스트(7)의 누적 Count 가 2→5 로 갱신되어야 한다 (status 재조회 없이).
            bus.Publish(MkDiff((7, 5)));

            if (store.MainQuest.Count != 5)
            {
                throw new Exception($"quest count not updated: {store.MainQuest.Count}");
            }
            store.Dispose();
        }

        private static void TestTrackDiffIgnoresMismatchedQuest()
        {
            (NetworkEventBus bus, TrackStore store, _) = NewStore();
            bus.Publish(MkStatus(7, 2, false, 0));

            // 다른 퀘스트(8)의 diff — 활성 퀘스트(7)의 Count 를 건드리면 안 된다.
            bus.Publish(MkDiff((8, 99)));

            if (store.MainQuest.No.Value != 7 || store.MainQuest.Count != 2)
            {
                throw new Exception(
                    $"mismatched-quest diff corrupted active quest: {store.MainQuest.No.Value}/" +
                    $"{store.MainQuest.Count}");
            }
            store.Dispose();
        }

        private static void TestTrackDiffDoesNotChangeIdentityOrState()
        {
            (NetworkEventBus bus, TrackStore store, _) = NewStore();
            TrackStatus status = MkStatus(7, 2, false, 0);
            status.MainQuest.State = EQuestState.InProgress;
            bus.Publish(status);

            // diff 의 MainQuest 가 (불가능하지만) 다른 State/Rewarded 를 들고 와도 무시:
            // diff 는 오직 Count 만 갱신한다.
            var diff = new TrackDiff
            {
                PlayTracks = new List<PlayTrack>(),
                MainQuest = new MainQuest
                {
                    No = new MainQuestNo(7),
                    Count = 4,
                    Rewarded = true,
                    State = EQuestState.Ready,
                },
            };
            bus.Publish(new TrackDiffEvent(diff));

            if (store.MainQuest.No.Value != 7 || store.MainQuest.Count != 4 ||
                store.MainQuest.Rewarded || store.MainQuest.State != EQuestState.InProgress)
            {
                throw new Exception(
                    $"diff changed identity/state: No={store.MainQuest.No.Value} " +
                    $"Count={store.MainQuest.Count} Rewarded={store.MainQuest.Rewarded} " +
                    $"State={store.MainQuest.State}");
            }
            store.Dispose();
        }

        private static void TestTrackDiffDisposeUnsubscribes()
        {
            (NetworkEventBus bus, TrackStore store, _) = NewStore();
            bus.Publish(MkStatus(1, 0, false, 0, ("2:100:0", 5)));
            store.Dispose();

            bus.Publish(MkDiff(null, ("2:100:0", 9)));

            // Dispose 후엔 구독이 해제되어 값이 그대로여야 한다.
            if (store.PlayTracks.Count != 1 || store.PlayTracks[0].Value != 5)
            {
                throw new Exception("TrackDiff after Dispose should not mutate the store");
            }
        }

        // 빈 TrackDiff 의 no-op 가드(TrackStore.HandleTrackDiff): play-track 키가 없고
        // MainQuest 가 null 이면 — 서버는 value-type co.FTrackDiff(omitempty 없음)라 무변화
        // 응답에도 present-but-empty 객체를 싣고, NetworkClientBase 가 이를 publish 전에
        // 걸러내지만, 누군가 직접 publish 하더라도 Store 는 발화하지 않아야 한다. 활성
        // 퀘스트의 Count/State/정체성과 PlayTracks 가 그대로여야 하고 MainQuestChanged 도
        // 안 떠야 한다(예: MainViewModel 의 헛된 재렌더 방지).
        private static void TestTrackDiffEmptyNullMainQuestSkips()
        {
            (NetworkEventBus bus, TrackStore store, _) = NewStore();
            TrackStatus status = MkStatus(7, 2, false, 0, ("2:100:0", 5));
            status.MainQuest.State = EQuestState.InProgress;
            bus.Publish(status);

            bool changedFired = false;
            store.MainQuestChanged += () => changedFired = true;

            // PlayTracks 빈 리스트 + MainQuest null = 무변화 신호.
            bus.Publish(new TrackDiffEvent(new TrackDiff { PlayTracks = new List<PlayTrack>() }));

            if (changedFired)
            {
                throw new Exception("empty TrackDiff must not fire MainQuestChanged");
            }
            if (store.MainQuest.No.Value != 7 || store.MainQuest.Count != 2 ||
                store.MainQuest.State != EQuestState.InProgress)
            {
                throw new Exception(
                    $"empty TrackDiff mutated main quest: No={store.MainQuest.No.Value} " +
                    $"Count={store.MainQuest.Count} State={store.MainQuest.State}");
            }
            if (store.PlayTracks.Count != 1 || store.PlayTracks[0].Key != "2:100:0" ||
                store.PlayTracks[0].Value != 5)
            {
                throw new Exception("empty TrackDiff mutated play tracks");
            }
            store.Dispose();
        }

        // 위와 같지만 MainQuest 가 null 이 아니라 rowless/zero sentinel(No==0). 이것도
        // "real main quest 없음" 으로 간주되어 동일하게 no-op 이어야 한다.
        private static void TestTrackDiffEmptyZeroMainQuestSkips()
        {
            (NetworkEventBus bus, TrackStore store, _) = NewStore();
            bus.Publish(MkStatus(7, 2, false, 0));

            bool changedFired = false;
            store.MainQuestChanged += () => changedFired = true;

            // No==0 = sentinel(실 퀘스트 아님) + PlayTracks 없음 → 무변화.
            var diff = new TrackDiff
            {
                PlayTracks = new List<PlayTrack>(),
                MainQuest = new MainQuest { No = new MainQuestNo(0), Count = 99 },
            };
            bus.Publish(new TrackDiffEvent(diff));

            if (changedFired)
            {
                throw new Exception("No==0 sentinel TrackDiff must not fire MainQuestChanged");
            }
            if (store.MainQuest.No.Value != 7 || store.MainQuest.Count != 2)
            {
                throw new Exception(
                    $"No==0 sentinel TrackDiff mutated active quest: No={store.MainQuest.No.Value} " +
                    $"Count={store.MainQuest.Count}");
            }
            store.Dispose();
        }

        // --- aggregator helpers ---

        // Aggregator bundle exposing the FakeUiViewState so the EnterAuction latch test can
        // open/close the 거래소 HUD (NewAggregatorFull discards it).
        private static (NetworkEventBus bus, TrackStore store, FakeCmsProvider cms, FakeUiViewState ui)
            NewAggregatorWithUi()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            var items = new FakeItemStore();
            var facilities = new FakeFacilityStore();
            var fleets = new FakeFleetStore();
            var crews = new FakeCrewStore();
            var cms = new FakeCmsProvider();
            var ui = new FakeUiViewState();
            var store = new TrackStore(bus, lobby, items, facilities, fleets, crews,
                new FakeAccountStore(), cms, ui);
            return (bus, store, cms, ui);
        }

        // EnterAuction (거래소 방문, No.14): opening the auction HUD latches the active quest's count
        // to QuestCount (a CLIENT memory write), and CLOSING the HUD must NOT drop it back — unlike a
        // current-state value. This is what keeps the reward quest Completable for a manual claim
        // after the full-screen overlay closes (the "progress goes up then down" bug otherwise).
        private static void TestEnterAuctionLatchOnOpen()
        {
            (NetworkEventBus bus, TrackStore store, FakeCmsProvider cms, FakeUiViewState ui)
                = NewAggregatorWithUi();

            cms.SetMainQuest(MkRow(14, ETrackingType.EnterAuction, 0, 0, 1, false));
            bus.Publish(MkStatus(14, 0, false, 0));

            // Before opening: latched count is 0 → not completable.
            if (store.ActiveQuestProgress != 0)
            {
                throw new Exception(
                    $"EnterAuction: pre-open progress should be 0, got {store.ActiveQuestProgress}");
            }

            // Open the 거래소 HUD → latch MainQuest.Count to QuestCount (1).
            ui.Open.Add(EUiView.Auction);
            ui.Raise();
            if (store.ActiveQuestProgress != 1)
            {
                throw new Exception(
                    $"EnterAuction: opening 거래소 HUD should latch progress to 1, got {store.ActiveQuestProgress}");
            }
            if (store.MainQuest.Count != 1)
            {
                throw new Exception(
                    $"EnterAuction: latch must write MainQuest.Count=1, got {store.MainQuest.Count}");
            }

            // Close the 거래소 HUD → progress must STAY 1 (latched), never drop to 0.
            ui.Open.Remove(EUiView.Auction);
            ui.Raise();
            if (store.ActiveQuestProgress != 1)
            {
                throw new Exception(
                    "EnterAuction: closing 거래소 HUD must NOT drop the latched progress, got "
                    + store.ActiveQuestProgress);
            }
        }

        private static CmsMainQuestRow MkRow(
            int no, ETrackingType type, int cond1, int cond2, int questCount, bool usePlayTrack)
        {
            return new CmsMainQuestRow
            {
                No = no,
                TrackingType = type,
                ConditionValue1 = cond1,
                ConditionValue2 = cond2,
                QuestCount = questCount,
                UsePlayTrack = usePlayTrack,
            };
        }

        // Build a placed facility of the given facility_no (State = Placed) so the PlaceFacility
        // current-state evaluator counts it.
        private static Facility MkPlacedFacility(int facilityNo)
        {
            return new Facility
            {
                No = new FacilityNo(facilityNo),
                State = EFacilityState.Placed,
            };
        }

        // --- aggregator tests ---

        // HasItem: active quest tracks item No 5001; setting the fake inventory then firing
        // ItemsChanged must recompute ActiveQuestProgress to the held amount and fire ONLY
        // ProgressChanged (a current-state tick never changes quest identity).
        private static void TestHasItemCurrentStateOnItemsChanged()
        {
            (NetworkEventBus bus, TrackStore store, _, FakeItemStore items, _, FakeCmsProvider cms)
                = NewAggregator();
            cms.SetMainQuest(MkRow(1, ETrackingType.HasItem, 5001, 0, 10, false));
            // Active quest is No 1 (HasItem). Status keeps Count==0 for current-state types.
            bus.Publish(MkStatus(1, 0, false, 0));

            int progressFires = 0;
            int identityFires = 0;
            store.ProgressChanged += () => progressFires++;
            store.MainQuestChanged += () => identityFires++;

            items.SetItemAmount(5001, 7);
            items.RaiseItemsChanged();

            if (store.ActiveQuestProgress != 7)
            {
                throw new Exception($"HasItem progress mismatch: {store.ActiveQuestProgress}");
            }
            if (progressFires != 1)
            {
                throw new Exception($"ProgressChanged should fire once, got {progressFires}");
            }
            if (identityFires != 0)
            {
                throw new Exception($"MainQuestChanged must NOT fire on a tick, got {identityFires}");
            }
            store.Dispose();
        }

        // PlaceFacility: active quest tracks facility_no 30; setting fake facilities then firing
        // FacilityUpdated must recompute ActiveQuestProgress to the placed count.
        private static void TestPlaceFacilityCurrentStateOnFacilityUpdated()
        {
            (NetworkEventBus bus, TrackStore store, _, _, FakeFacilityStore facilities,
                FakeCmsProvider cms) = NewAggregator();
            cms.SetMainQuest(MkRow(8, ETrackingType.PlaceFacility, 30, 0, 1, false));
            bus.Publish(MkStatus(8, 0, false, 0));

            int progressFires = 0;
            store.ProgressChanged += () => progressFires++;

            facilities.SetFacilities(new[] { MkPlacedFacility(30), MkPlacedFacility(30), MkPlacedFacility(99) });
            facilities.RaiseFacilityUpdated();

            if (store.ActiveQuestProgress != 2)
            {
                throw new Exception($"PlaceFacility count mismatch: {store.ActiveQuestProgress}");
            }
            if (progressFires != 1)
            {
                throw new Exception($"ProgressChanged should fire once, got {progressFires}");
            }
            store.Dispose();
        }

        // Accumulating (GetItem): ActiveQuestProgress reads MainQuest.Count; a TrackDiff advancing
        // the count recomputes the cache and fires ProgressChanged.
        private static void TestAccumulatingProgressViaTrackDiff()
        {
            (NetworkEventBus bus, TrackStore store, _, _, _, FakeCmsProvider cms) = NewAggregator();
            cms.SetMainQuest(MkRow(7, ETrackingType.GetItem, 0, 0, 5, false));
            TrackStatus status = MkStatus(7, 2, false, 0);
            status.MainQuest.State = EQuestState.InProgress;
            bus.Publish(status);

            if (store.ActiveQuestProgress != 2)
            {
                throw new Exception($"initial accumulating progress mismatch: {store.ActiveQuestProgress}");
            }

            int progressFires = 0;
            store.ProgressChanged += () => progressFires++;

            bus.Publish(MkDiff((7, 4)));

            if (store.MainQuest.Count != 4 || store.ActiveQuestProgress != 4)
            {
                throw new Exception(
                    $"accumulating advance mismatch: Count={store.MainQuest.Count} " +
                    $"Progress={store.ActiveQuestProgress}");
            }
            if (progressFires != 1)
            {
                throw new Exception($"ProgressChanged should fire once on TrackDiff, got {progressFires}");
            }
            store.Dispose();
        }

        // Chaining: every identity ingest (status, accept, reward) must fire BOTH MainQuestChanged
        // AND ProgressChanged.
        private static void TestIdentityChaining()
        {
            (NetworkEventBus bus, TrackStore store, _, _, _, FakeCmsProvider cms) = NewAggregator();
            cms.SetMainQuest(MkRow(1, ETrackingType.GetItem, 0, 0, 5, false));

            int identity = 0;
            int progress = 0;
            store.MainQuestChanged += () => identity++;
            store.ProgressChanged += () => progress++;

            // status
            bus.Publish(MkStatus(1, 1, false, 0));
            // accept
            bus.Publish(new TrackMainQuestAccept
            {
                MainQuest = new MainQuest
                {
                    No = new MainQuestNo(1), Count = 1, Rewarded = false, State = EQuestState.InProgress,
                },
            });
            // reward (advance to a new quest)
            cms.SetMainQuest(MkRow(2, ETrackingType.GetItem, 0, 0, 5, false));
            bus.Publish(new TrackMainQuestReward
            {
                NewMainQuestNo = new MainQuestNo(2),
                Rewarded = false,
                State = EQuestState.Ready,
                ItemDiff = new List<Item>(),
            });

            if (identity != 3 || progress != 3)
            {
                throw new Exception(
                    $"identity ingests must chain both signals: identity={identity} progress={progress}");
            }
            store.Dispose();
        }

        // Idempotency: two identical dispatches leave ActiveQuestProgress stable and each dispatch
        // fires exactly one ProgressChanged.
        private static void TestIdempotentDoubleDispatch()
        {
            (NetworkEventBus bus, TrackStore store, _, FakeItemStore items, _, FakeCmsProvider cms)
                = NewAggregator();
            cms.SetMainQuest(MkRow(1, ETrackingType.HasItem, 5001, 0, 10, false));
            bus.Publish(MkStatus(1, 0, false, 0));
            items.SetItemAmount(5001, 3);

            int progressFires = 0;
            store.ProgressChanged += () => progressFires++;

            items.RaiseItemsChanged();
            int after1 = store.ActiveQuestProgress;
            items.RaiseItemsChanged();
            int after2 = store.ActiveQuestProgress;

            if (after1 != 3 || after2 != 3)
            {
                throw new Exception($"idempotent recompute mismatch: {after1}/{after2}");
            }
            if (progressFires != 2)
            {
                throw new Exception($"each dispatch fires one ProgressChanged, got {progressFires}");
            }
            store.Dispose();
        }

        // Single-signal: one dispatch raises exactly one ProgressChanged (verified across a status
        // ingest and an item tick).
        private static void TestExactlyOneProgressChangedPerDispatch()
        {
            (NetworkEventBus bus, TrackStore store, _, FakeItemStore items, _, FakeCmsProvider cms)
                = NewAggregator();
            cms.SetMainQuest(MkRow(1, ETrackingType.HasItem, 5001, 0, 10, false));

            int progressFires = 0;
            store.ProgressChanged += () => progressFires++;

            bus.Publish(MkStatus(1, 0, false, 0)); // dispatch 1
            if (progressFires != 1)
            {
                throw new Exception($"status dispatch should fire one ProgressChanged, got {progressFires}");
            }

            items.RaiseItemsChanged(); // dispatch 2
            if (progressFires != 2)
            {
                throw new Exception($"item tick should add one ProgressChanged, got {progressFires}");
            }
            store.Dispose();
        }

        // Clear / session-expiry resets ActiveQuestProgress to 0 and fires ProgressChanged.
        private static void TestClearResetsAndFires()
        {
            (NetworkEventBus bus, TrackStore store, StubLobbyClient lobby, FakeItemStore items, _,
                FakeCmsProvider cms) = NewAggregator();
            cms.SetMainQuest(MkRow(1, ETrackingType.HasItem, 5001, 0, 10, false));
            bus.Publish(MkStatus(1, 0, false, 0));
            items.SetItemAmount(5001, 5);
            items.RaiseItemsChanged();
            if (store.ActiveQuestProgress != 5)
            {
                throw new Exception($"precondition: progress should be 5, got {store.ActiveQuestProgress}");
            }

            int progressFires = 0;
            store.ProgressChanged += () => progressFires++;

            lobby.RaiseOnSessionExpired();

            if (store.ActiveQuestProgress != 0)
            {
                throw new Exception($"Clear should reset progress to 0, got {store.ActiveQuestProgress}");
            }
            if (progressFires != 1)
            {
                throw new Exception($"Clear should fire one ProgressChanged, got {progressFires}");
            }
            store.Dispose();
        }

        // Dual ItemDiff+TrackDiff: an acquisition carrying both diffs publishes them separately, so
        // TrackStore recomputes on each. The wholesale recompute is order-independent — applying
        // ItemDiff(item tick)-then-TrackDiff vs TrackDiff-then-ItemDiff converges to the same final
        // ActiveQuestProgress. Modeled here with a HasItem quest: the item tick changes current
        // state, the TrackDiff has no matching key so it is a pure recompute trigger.
        private static void TestDualDiffOrderIndependent()
        {
            // Order A: items first, then a (no-op-key) play-track diff.
            (NetworkEventBus busA, TrackStore storeA, _, FakeItemStore itemsA, _, FakeCmsProvider cmsA)
                = NewAggregator();
            cmsA.SetMainQuest(MkRow(1, ETrackingType.HasItem, 5001, 0, 10, false));
            busA.Publish(MkStatus(1, 0, false, 0));
            itemsA.SetItemAmount(5001, 4);
            itemsA.RaiseItemsChanged();
            busA.Publish(MkDiff(null, ("9:0:0", 1)));
            int finalA = storeA.ActiveQuestProgress;
            storeA.Dispose();

            // Order B: the diff first, then the item tick.
            (NetworkEventBus busB, TrackStore storeB, _, FakeItemStore itemsB, _, FakeCmsProvider cmsB)
                = NewAggregator();
            cmsB.SetMainQuest(MkRow(1, ETrackingType.HasItem, 5001, 0, 10, false));
            busB.Publish(MkStatus(1, 0, false, 0));
            itemsB.SetItemAmount(5001, 4);
            busB.Publish(MkDiff(null, ("9:0:0", 1)));
            itemsB.RaiseItemsChanged();
            int finalB = storeB.ActiveQuestProgress;
            storeB.Dispose();

            if (finalA != 4 || finalB != 4 || finalA != finalB)
            {
                throw new Exception($"dual-diff order dependence: A={finalA} B={finalB}");
            }
        }

        // Dual ItemDiff+TrackDiff for an ACCUMULATING (GetItem) quest — the case the HasItem
        // dual-diff test sidesteps (its TrackDiff key is a no-op). For an accumulating quest the
        // item tick recomputes against the still-stale MainQuest.Count BEFORE the TrackDiff advances
        // it, producing a one-frame-stale intermediate; the trailing TrackDiff corrects it. Both
        // apply orders MUST converge to the same FINAL ActiveQuestProgress (== the advanced Count).
        // The transient is harmless: both ProgressChanged fire within one synchronous Publish stack,
        // before any frame is presented. This test locks the convergence guarantee for the
        // accumulating path (the order-independence comment in TrackStore was only proven for HasItem).
        private static void TestDualDiffAccumulatingOrderIndependent()
        {
            // Order A: item tick first (reads stale Count=2), then TrackDiff advances Count to 5.
            (NetworkEventBus busA, TrackStore storeA, _, FakeItemStore itemsA, _, FakeCmsProvider cmsA)
                = NewAggregator();
            cmsA.SetMainQuest(MkRow(7, ETrackingType.GetItem, 0, 0, 10, false));
            busA.Publish(MkStatus(7, 2, false, 0));
            itemsA.RaiseItemsChanged();
            int transientA = storeA.ActiveQuestProgress; // documented one-frame-stale intermediate
            busA.Publish(MkDiff((7, 5)));
            int finalA = storeA.ActiveQuestProgress;
            storeA.Dispose();

            // Order B: TrackDiff first (Count→5), then the item tick (recomputes off the new Count).
            (NetworkEventBus busB, TrackStore storeB, _, FakeItemStore itemsB, _, FakeCmsProvider cmsB)
                = NewAggregator();
            cmsB.SetMainQuest(MkRow(7, ETrackingType.GetItem, 0, 0, 10, false));
            busB.Publish(MkStatus(7, 2, false, 0));
            busB.Publish(MkDiff((7, 5)));
            itemsB.RaiseItemsChanged();
            int finalB = storeB.ActiveQuestProgress;
            storeB.Dispose();

            if (transientA != 2)
            {
                throw new Exception($"expected stale-then-corrected intermediate of 2, got {transientA}");
            }
            if (finalA != 5 || finalB != 5 || finalA != finalB)
            {
                throw new Exception($"accumulating dual-diff order dependence: A={finalA} B={finalB}");
            }
        }

        // Production: count facilities running recipe cond1 that also have a crew assigned. Only
        // facilities with BOTH ProductionNo==recipeNo AND AssignedCrewNo!=0 count. Mirrors server
        // Production check in wtrack/main_quest.go GetNonAccumulatingValue (Production case).
        private static void TestProductionCurrentStateOnFacilityUpdated()
        {
            (NetworkEventBus bus, TrackStore store, _, _, FakeFacilityStore facilities,
                FakeCmsProvider cms, _, _) = NewAggregatorFull();
            cms.SetMainQuest(MkRow(1, ETrackingType.Production, 500, 0, 2, false));
            bus.Publish(MkStatus(1, 0, false, 0));

            int progressFires = 0;
            store.ProgressChanged += () => progressFires++;

            // 2 qualifying: recipe 500 + crew assigned (crews 7 and 8).
            // Excluded: recipe 500 but no crew (AssignedCrewNo==0).
            // Excluded: recipe 501 with crew 9 (wrong recipe).
            facilities.SetFacilities(new[]
            {
                new Facility { No = new FacilityNo(1001), ProductionNo = new ProductionNo(500), AssignedCrewNo = new CrewNo(7) },
                new Facility { No = new FacilityNo(1002), ProductionNo = new ProductionNo(500), AssignedCrewNo = new CrewNo(8) },
                new Facility { No = new FacilityNo(1003), ProductionNo = new ProductionNo(500), AssignedCrewNo = new CrewNo(0) },
                new Facility { No = new FacilityNo(1004), ProductionNo = new ProductionNo(501), AssignedCrewNo = new CrewNo(9) },
            });
            facilities.RaiseFacilityUpdated();

            if (store.ActiveQuestProgress != 2)
            {
                throw new Exception(
                    $"Production: expected 2 (recipe+crew), got {store.ActiveQuestProgress}");
            }
            if (progressFires != 1)
            {
                throw new Exception($"ProgressChanged should fire once, got {progressFires}");
            }
            store.Dispose();
        }

        // ArrivePort: 1 when FirstFleet is stationary at the port's tile coords (within DockRadius),
        // 0 when it is elsewhere. FleetDockStatus.IsDockedAtPort requires Pos==Target (stationary)
        // AND OceanPortProximity.IsWithinDockRadius (DockRadius.Value==3, so distance<=3 tiles).
        // This test places the fleet exactly on the port tile (distance 0) to satisfy both, then
        // moves it far away to verify the drop to 0. The "recompute" reuses FacilityUpdated as the
        // cheapest available tick (the store recomputes on any current-state event).
        private static void TestArrivePortCurrentState()
        {
            (NetworkEventBus bus, TrackStore store, _, _, FakeFacilityStore facilities,
                FakeCmsProvider cms, FakeFleetStore fleets, _) = NewAggregatorFull();

            const int portNo = 11;
            const int portX = 100;
            const int portY = 100;
            cms.SetMainQuest(MkRow(2, ETrackingType.ArrivePort, portNo, 0, 1, false));
            cms.SetPort(new CmsPortRow { No = portNo, PosX = portX, PosY = portY });
            bus.Publish(MkStatus(2, 0, false, 0));

            // Fleet docked exactly at port tile: Pos==Target (stationary) and distance==0 (<=3).
            var dockedFleet = new Fleet
            {
                No = new DefaultFleetNo(1),
                PosX = portX, PosY = portY,
                TargetPosX = portX, TargetPosY = portY,
            };
            fleets.FirstFleet = dockedFleet;
            // Trigger recompute via a FacilityUpdated tick (no fleet-target-update event on the
            // fake; any current-state tick is sufficient — the store recomputes wholesale).
            facilities.RaiseFacilityUpdated();

            if (store.ActiveQuestProgress != 1)
            {
                throw new Exception(
                    $"ArrivePort: docked fleet should give progress 1, got {store.ActiveQuestProgress}");
            }

            // Move the fleet far away (stationary at 200,200 — distance 141 tiles from port).
            var farFleet = new Fleet
            {
                No = new DefaultFleetNo(1),
                PosX = 200, PosY = 200,
                TargetPosX = 200, TargetPosY = 200,
            };
            fleets.FirstFleet = farFleet;
            facilities.RaiseFacilityUpdated();

            if (store.ActiveQuestProgress != 0)
            {
                throw new Exception(
                    $"ArrivePort: fleet at (200,200) should give progress 0, got {store.ActiveQuestProgress}");
            }

            // EXCLUSION: fleet is MOVING — Pos is at/near the port tile but Target differs.
            // FleetDockStatus.IsDockedAtPort requires stationary (PosX==TargetPosX && PosY==TargetPosY).
            // A mid-voyage fleet whose current position happens to be near the port must NOT count
            // as docked — this guards the mirror of the server rule.
            var movingNearPortFleet = new Fleet
            {
                No = new DefaultFleetNo(1),
                PosX = portX, PosY = portY,       // currently near/at the port tile
                TargetPosX = portX + 50, TargetPosY = portY + 50, // but heading elsewhere
            };
            fleets.FirstFleet = movingNearPortFleet;
            facilities.RaiseFacilityUpdated();

            if (store.ActiveQuestProgress != 0)
            {
                throw new Exception(
                    $"ArrivePort: moving fleet near port (Pos==port but Target!=Pos) must give 0, " +
                    $"got {store.ActiveQuestProgress}");
            }
            store.Dispose();
        }

        // HasCargo: amount of item cond1 in the fleet identified by cond2 (fleet idx == Fleet.No).
        // Only the fleet whose No.Value==cond2 is read — a second fleet carrying the same item
        // must NOT contribute (exclusion check). Triggers via FleetCargoChanged.
        private static void TestHasCargoCurrentStateOnFleetCargoChanged()
        {
            (NetworkEventBus bus, TrackStore store, _, _, _,
                FakeCmsProvider cms, FakeFleetStore fleets, _) = NewAggregatorFull();

            // Quest: item 300, fleet idx 1, need 1.
            cms.SetMainQuest(MkRow(3, ETrackingType.HasCargo, 300, 1, 1, false));
            bus.Publish(MkStatus(3, 0, false, 0));

            // Fleet No==1 (idx 1): carries 5 of item 300 — this is the queried fleet.
            // Fleet No==2 (idx 2): carries 9 of item 300 — must be excluded (wrong idx).
            fleets.SetFleets(new[]
            {
                new Fleet
                {
                    No = new DefaultFleetNo(1),
                    Cargos = new List<FleetCargo>
                    {
                        new FleetCargo { ItemNo = new ItemNo(300), Amount = 5 },
                    },
                },
                new Fleet
                {
                    No = new DefaultFleetNo(2),
                    Cargos = new List<FleetCargo>
                    {
                        new FleetCargo { ItemNo = new ItemNo(300), Amount = 9 },
                    },
                },
            });

            int progressFires = 0;
            store.ProgressChanged += () => progressFires++;
            fleets.RaiseFleetCargoChanged();

            if (store.ActiveQuestProgress != 5)
            {
                throw new Exception(
                    $"HasCargo: fleet idx 1 carries 5, expected 5, got {store.ActiveQuestProgress}");
            }
            if (progressFires != 1)
            {
                throw new Exception($"ProgressChanged should fire once, got {progressFires}");
            }
            store.Dispose();
        }

        // HasItem (facility-type): item row maps to a facility via FacilityNoRows[0].No. The
        // evaluator routes to facilityStore.CountByNo instead of the inventory. QuestCount==2 so
        // having 2 placed facilities of that facility_no satisfies the quest.
        private static void TestHasItemFacilityTypeCurrentState()
        {
            (NetworkEventBus bus, TrackStore store, _, _, FakeFacilityStore facilities,
                FakeCmsProvider cms, _, _) = NewAggregatorFull();

            // item No 700 → EItemType.Facility, points to facility_no 7000.
            var facilityItemRow = new CmsItemRow
            {
                No = 700,
                ItemType = EItemType.Facility,
                FacilityNoRows = new List<CmsFacilityRow>
                {
                    new CmsFacilityRow { No = 7000 },
                },
            };
            cms.SetItem(facilityItemRow);
            cms.SetMainQuest(MkRow(4, ETrackingType.HasItem, 700, 0, 2, false));
            bus.Publish(MkStatus(4, 0, false, 0));

            int progressFires = 0;
            store.ProgressChanged += () => progressFires++;

            // 2 facilities of No 7000 (any state — CountByNo counts all).
            // 1 facility of No 9999 (excluded — wrong facility_no).
            facilities.SetFacilities(new[]
            {
                new Facility { No = new FacilityNo(7000) },
                new Facility { No = new FacilityNo(7000) },
                new Facility { No = new FacilityNo(9999) },
            });
            facilities.RaiseFacilityUpdated();

            if (store.ActiveQuestProgress != 2)
            {
                throw new Exception(
                    $"HasItem(facility-type): expected 2 facilities of No 7000, got {store.ActiveQuestProgress}");
            }
            if (progressFires != 1)
            {
                throw new Exception($"ProgressChanged should fire once, got {progressFires}");
            }
            store.Dispose();
        }

        // HasItem (crew-type): item row maps to a crew via CrewNoRows[0].No. The evaluator scans
        // crewStore.Crews for a matching crew No — returns 1 if found, 0 if not. There is no
        // dedicated crew change event, so the recompute rides a FacilityUpdated tick (accepted
        // staleness: documented in TrackStore.OnFleetCargoChanged comment).
        private static void TestHasItemCrewTypeCurrentState()
        {
            (NetworkEventBus bus, TrackStore store, _, _, FakeFacilityStore facilities,
                FakeCmsProvider cms, _, FakeCrewStore crews) = NewAggregatorFull();

            // item No 800 → EItemType.Crew, points to crew_no 8000.
            var crewItemRow = new CmsItemRow
            {
                No = 800,
                ItemType = EItemType.Crew,
                CrewNoRows = new List<CmsCrewRow>
                {
                    new CmsCrewRow { No = 8000 },
                },
            };
            cms.SetItem(crewItemRow);
            cms.SetMainQuest(MkRow(5, ETrackingType.HasItem, 800, 0, 1, false));
            bus.Publish(MkStatus(5, 0, false, 0));

            // Crew No 8000 present → progress 1.
            crews.SetCrews(new[] { new Crew { No = new CrewNo(8000) } });
            facilities.RaiseFacilityUpdated();

            if (store.ActiveQuestProgress != 1)
            {
                throw new Exception(
                    $"HasItem(crew-type): crew 8000 present, expected 1, got {store.ActiveQuestProgress}");
            }

            // Empty crew store → progress 0 (exclusion: crew not hired).
            crews.SetCrews(System.Array.Empty<Crew>());
            facilities.RaiseFacilityUpdated();

            if (store.ActiveQuestProgress != 0)
            {
                throw new Exception(
                    $"HasItem(crew-type): crew absent, expected 0, got {store.ActiveQuestProgress}");
            }
            store.Dispose();
        }

        // --- stub ---

        // Controllable UI-view-open fake: tests can add keys to Open and call Raise() to
        // simulate a HUD/popup open/close tick. Default empty ⇒ no view open.
        private sealed class FakeUiViewState : IReadOnlyUiViewState
        {
            public readonly HashSet<EUiView> Open = new HashSet<EUiView>();
            public event Action Changed;
            public bool IsOpen(EUiView key) => Open.Contains(key);
            public void Raise() => Changed?.Invoke();
        }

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
            public UniTask<NetworkResponse<FacilityBuy>> ReqFacilityBuy(FacilityNo no, int posX, int posY, int direction, EFacilityState state, Action<FacilityBuy> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TradePortStatus>> ReqTradePortStatus(PortNo portNo, Action<TradePortStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TradeBuy>> ReqTradeBuy(PortNo portNo, GoodsNo goodsNo, int price, int count, Action<TradeBuy> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TradeSell>> ReqTradeSell(PortNo portNo, GoodsNo goodsNo, int price, int count, Action<TradeSell> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TownInvest>> ReqTownInvest(
                PortNo portNo, long goldCount, Action<TownInvest> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<ItemLoadCargo>> ReqItemLoadCargo(DefaultFleetNo f, ItemNo n, int c, Action<ItemLoadCargo> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<ItemUnloadCargo>> ReqItemUnloadCargo(DefaultFleetNo f, ItemNo n, int c, Action<ItemUnloadCargo> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<ItemUnloadAllCargo>> ReqItemUnloadAllCargo(DefaultFleetNo f, Action<ItemUnloadAllCargo> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityLevelUpStorage>> ReqFacilityLevelUpStorage(FacilityId id, Action<FacilityLevelUpStorage> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatStorageLevel>> ReqCheatStorageLevel(int level, Action<CheatStorageLevel> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatFacilityProducingStart>> ReqCheatFacilityProducingStart(FacilityId id, int elapsedSec, Action<CheatFacilityProducingStart> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CrewStatus>> ReqCrewStatus(Action<CrewStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<PortStatus>> ReqPortStatus(
                Action<PortStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CrewPortStatus>> ReqCrewPortStatus(
                PortNo portNo, Action<CrewPortStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CrewHire>> ReqCrewHire(
                PortNo portNo, CrewNo crewNo, Action<CrewHire> s = null, Action<Proto> e = null)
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
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.FleetBuildShip>> ReqFleetBuildShip(FS1.Cms.ShipNo shipNo, System.Action<FS1.Network.L2C.FleetBuildShip> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.FleetGetShip>> ReqFleetGetShip(System.Action<FS1.Network.L2C.FleetGetShip> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.AuctionStatus>> ReqAuctionStatus(System.Action<FS1.Network.L2C.AuctionStatus> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.AuctionRegister>> ReqAuctionRegister(FS1.Cms.EAuctionCategory category, FS1.Cms.ItemNo productNo, FS1.Cms.ItemId itemId, long price, int count, System.Action<FS1.Network.L2C.AuctionRegister> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.AuctionQueryProducts>> ReqAuctionQueryProducts(FS1.Cms.EAuctionCategory category, FS1.Cms.EAuctionSortPolicy sortPolicy, int page, System.Collections.Generic.IReadOnlyList<FS1.Cms.ItemNo> productNos = null, System.Action<FS1.Network.L2C.AuctionQueryProducts> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.AuctionQuerySalePrices>> ReqAuctionQuerySalePrices(FS1.Cms.EAuctionCategory category, FS1.Cms.ItemNo productNo, System.Action<FS1.Network.L2C.AuctionQuerySalePrices> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.AuctionBuy>> ReqAuctionBuy(FS1.Cms.AuctionProductId id, System.Action<FS1.Network.L2C.AuctionBuy> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.AuctionCancel>> ReqAuctionCancel(FS1.Cms.AuctionProductId id, System.Action<FS1.Network.L2C.AuctionCancel> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.AuctionReceiveProceeds>> ReqAuctionReceiveProceeds(System.Collections.Generic.List<FS1.Cms.AuctionProductId> ids, System.Action<FS1.Network.L2C.AuctionReceiveProceeds> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.AuctionReregister>> ReqAuctionReregister(FS1.Cms.AuctionProductId id, long price, System.Action<FS1.Network.L2C.AuctionReregister> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public UniTask<NetworkResponse<FleetAssignCrew>> ReqFleetAssignCrew(ShipId shipId, List<CrewNo> crewNos, Action<FleetAssignCrew> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FleetChangeFleet>> ReqFleetChangeFleet(DefaultFleetNo fleetIdx, int formationIdx, ShipId shipId, List<CrewNo> crewNos, Action<FleetChangeFleet> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatItem>> ReqCheatItem(ItemNo no, long amt, int lv = 0, Action<CheatItem> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatNewUniqueItem>> ReqCheatNewUniqueItem(ItemNo no, Action<CheatNewUniqueItem> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatDelUniqueItem>> ReqCheatDelUniqueItem(ItemId id, Action<CheatDelUniqueItem> s = null, Action<Proto> e = null)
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
            public UniTask<NetworkResponse<TrackMainQuestComplete>> ReqTrackMainQuestComplete(MainQuestNo mainQuestNo, Action<TrackMainQuestComplete> s = null, Action<Proto> e = null)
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
            public UniTask<NetworkResponse<ExpandTile>> ReqExpandTile(Action<ExpandTile> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<RegisterNickname>> ReqRegisterNickname(string nickname, Action<RegisterNickname> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<MailDelete>> ReqMailDelete(List<MailId> ids, Action<MailDelete> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatMail>> ReqCheatMail(MailNo cmsId, string title, string body, string attachment, int expirationSec, Action<CheatMail> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatMail>> ReqCheatPendingMail(MailNo cmsId, string title, string body, string attachment, int expirationSec, Action<CheatMail> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();

            // Guild (길드) — throwing stubs (US-009): these tests do not exercise the guild port.
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildCreate>> ReqGuildCreate(string name, FS1.Cms.EGuildJoinPolicy joinPolicy, int emblemNo, Action<FS1.Network.L2C.GuildCreate> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildJoin>> ReqGuildJoin(FS1.Cms.GuildId guildId, string message, Action<FS1.Network.L2C.GuildJoin> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildApplicants>> ReqGuildApplicants(FS1.Cms.GuildId guildId, Action<FS1.Network.L2C.GuildApplicants> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildNoticesGet>> ReqGuildNoticesGet(Action<FS1.Network.L2C.GuildNoticesGet> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildNoticesMarkRead>> ReqGuildNoticesMarkRead(Action<FS1.Network.L2C.GuildNoticesMarkRead> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildApprove>> ReqGuildApprove(FS1.Cms.GuildId guildId, FS1.Cms.UserId userId, Action<FS1.Network.L2C.GuildApprove> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildReject>> ReqGuildReject(FS1.Cms.GuildId guildId, FS1.Cms.UserId userId, Action<FS1.Network.L2C.GuildReject> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildLeave>> ReqGuildLeave(Action<FS1.Network.L2C.GuildLeave> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildKick>> ReqGuildKick(FS1.Cms.UserId userId, Action<FS1.Network.L2C.GuildKick> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildTransferMaster>> ReqGuildTransferMaster(FS1.Cms.UserId userId, Action<FS1.Network.L2C.GuildTransferMaster> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildAppointVice>> ReqGuildAppointVice(FS1.Cms.UserId userId, Action<FS1.Network.L2C.GuildAppointVice> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildRemoveVice>> ReqGuildRemoveVice(FS1.Cms.UserId userId, Action<FS1.Network.L2C.GuildRemoveVice> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildDisband>> ReqGuildDisband(Action<FS1.Network.L2C.GuildDisband> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildStatus>> ReqGuildStatus(Action<FS1.Network.L2C.GuildStatus> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildMembers>> ReqGuildMembers(FS1.Cms.GuildId guildId, Action<FS1.Network.L2C.GuildMembers> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildSearch>> ReqGuildSearch(string text, Action<FS1.Network.L2C.GuildSearch> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildSetEmblem>> ReqGuildSetEmblem(int emblemNo, Action<FS1.Network.L2C.GuildSetEmblem> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildSetNotice>> ReqGuildSetNotice(string notice, Action<FS1.Network.L2C.GuildSetNotice> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildStorageGet>> ReqGuildStorageGet(Action<FS1.Network.L2C.GuildStorageGet> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildStorageDeposit>> ReqGuildStorageDeposit(FS1.Cms.ItemNo itemNo, long amount, Action<FS1.Network.L2C.GuildStorageDeposit> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildStorageWithdraw>> ReqGuildStorageWithdraw(FS1.Cms.ItemNo itemNo, long amount, Action<FS1.Network.L2C.GuildStorageWithdraw> s = null, Action<Proto> e = null) => throw new NotImplementedException();
public UniTask<NetworkResponse<FS1.Network.L2C.FriendRecommend>> ReqFriendRecommend(Action<FS1.Network.L2C.FriendRecommend> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendSearch>> ReqFriendSearch(string text, Action<FS1.Network.L2C.FriendSearch> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendList>> ReqFriendList(Action<FS1.Network.L2C.FriendList> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendPresence>> ReqFriendPresence(Action<FS1.Network.L2C.FriendPresence> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendAddRequest>> ReqFriendAddRequest(FS1.Cms.UserId targetUserId, Action<FS1.Network.L2C.FriendAddRequest> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendRespond>> ReqFriendRespond(FS1.Cms.UserId userId, bool accept, Action<FS1.Network.L2C.FriendRespond> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendDelete>> ReqFriendDelete(FS1.Cms.UserId userId, Action<FS1.Network.L2C.FriendDelete> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendVisit>> ReqFriendVisit(FS1.Cms.UserId userId, Action<FS1.Network.L2C.FriendVisit> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendHelpFacility>> ReqFriendHelpFacility(FS1.Cms.UserId friendUserId, FS1.Cms.FacilityId facilityId, Action<FS1.Network.L2C.FriendHelpFacility> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendBlock>> ReqFriendBlock(FS1.Cms.UserId userId, Action<FS1.Network.L2C.FriendBlock> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendUnblock>> ReqFriendUnblock(FS1.Cms.UserId userId, Action<FS1.Network.L2C.FriendUnblock> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuestbookWrite>> ReqGuestbookWrite(FS1.Cms.UserId ownerUserId, string text, Action<FS1.Network.L2C.GuestbookWrite> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuestbookDelete>> ReqGuestbookDelete(FS1.Cms.UserId ownerUserId, FS1.Cms.GuestbookId entryId, Action<FS1.Network.L2C.GuestbookDelete> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuestbookList>> ReqGuestbookList(FS1.Cms.UserId ownerUserId, Action<FS1.Network.L2C.GuestbookList> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.ProfileSetImage>> ReqProfileSetImage(FS1.Cms.CrewNo crewNo, Action<FS1.Network.L2C.ProfileSetImage> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.ProfileSetIntro>> ReqProfileSetIntro(string intro, Action<FS1.Network.L2C.ProfileSetIntro> s = null, Action<Proto> e = null) => throw new NotImplementedException();
        }
    }
}
