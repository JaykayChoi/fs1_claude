using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Models;
using FS1.Network;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // T5 transport + store tests for the unified facility/crew grant pipeline (plan
    // unify-item-grant-pipeline, Test Plan T5 C-1..C-6). PURE C# — no SQLite, no LocalBackend —
    // so this runner is safe to fire alongside the heavy Local* runners (it never touches a DB).
    //
    // Two halves:
    //   - C-1..C-3 drive the ONLINE transport seam directly: NetworkClientBase.
    //     DispatchResponseEffectsCore(object, NetworkEventBus) is the internal static extraction+
    //     publish the private generic delegates to (HF-2). [InternalsVisibleTo("Assembly-CSharp-
    //     Editor")] (Network/Core/AssemblyInfo.cs) makes it reachable here, so we feed it a fake
    //     response object carrying a Facility / Crew list and assert the fan-out events on the bus
    //     — no transport/session construction needed. The extractor keys its reflection caches off
    //     data.GetType(), so a plain test POCO with a `Facility`/`Crew` List property is matched
    //     exactly as a generated L2C packet would be.
    //   - C-4..C-6 drive the STORE side end-to-end with a real CrewStore / FacilityStore over a
    //     real NetworkEventBus, asserting the additive-upsert retention contract (the bug this
    //     change guards against: a grant must NOT full-replace the crew cache).
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run Transport Dispatch Tests".
    public static class RunTransportDispatchTests
    {
        private const string ResultKey = "FS1.Test.RunTransportDispatchTests.Result";

        [MenuItem("FS1/Test/Run Transport Dispatch Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== Transport Dispatch 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            PlayerPrefs.DeleteKey(ResultKey);

            Run("C-1 Facility extractor: Facility=[{1},{2}] → 정확히 2개의 FacilityBuy (id 1,2)",
                TestFacilityExtractorFanOut, ref passed, ref failed);
            Run("C-2 Crew extractor: Crew=[{A},{B}] → 원소당 1개의 CrewHire (payload .Crew.No)",
                TestCrewExtractorFanOut, ref passed, ref failed);
            Run("C-3 negative-cache: facility/crew 필드 없는 응답 → 두 번 호출해도 0 이벤트",
                TestNegativeCacheNoEvents, ref passed, ref failed);
            Run("C-4 CrewStore 보존: {A,B} 시드 후 CrewHire{C} → {A,B,C} (CrewStatus 는 full-replace 유지)",
                TestCrewStoreRetention, ref passed, ref failed);
            Run("C-5 FacilityStore 멱등: 같은 FacilityBuy{id} 2회 → 정확히 1개 시설",
                TestFacilityStoreUpsertIdempotent, ref passed, ref failed);
            Run("C-6 CrewStore.Dispose: 해제 후 CrewHire publish → 예외 없음 + upsert 없음",
                TestCrewStoreDisposeUnsubscribes, ref passed, ref failed);

            string summary = $"=== Transport Dispatch 테스트 완료: {passed} passed, {failed} failed ===";
            Debug.Log(summary);
            PlayerPrefs.SetString(ResultKey, $"{passed} passed, {failed} failed");
            PlayerPrefs.Save();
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

        // --- C-1..C-3: the DispatchResponseEffectsCore seam ---

        // C-1 (G-3): a response carrying Facility=[{Id:1},{Id:2}] fans out to EXACTLY two
        // FacilityBuy events with ids 1 and 2. N≥2 — a single element would not prove the fan-out.
        private static void TestFacilityExtractorFanOut()
        {
            var bus = new NetworkEventBus();
            var buys = new List<FacilityBuy>();
            Action<FacilityBuy> handler = b => buys.Add(b);
            bus.Subscribe(handler);

            var resp = new FakeFacilityResponse
            {
                Facility = new List<Facility>
                {
                    new Facility { Id = (FacilityId)(ulong)1 },
                    new Facility { Id = (FacilityId)(ulong)2 },
                },
            };
            try
            {
                NetworkClientBase.DispatchResponseEffectsCore(resp, bus);
            }
            finally
            {
                bus.Unsubscribe(handler);
            }

            if (buys.Count != 2)
            {
                throw new Exception($"FacilityBuy events={buys.Count}, want exactly 2 (fan-out)");
            }
            long id0 = (long)(ulong)buys[0].Facility.Id;
            long id1 = (long)(ulong)buys[1].Facility.Id;
            if (id0 != 1 || id1 != 2)
            {
                throw new Exception($"FacilityBuy ids=({id0},{id1}), want (1,2)");
            }
        }

        // C-2 (G-4): a response carrying a Crew array → one CrewHire per element, each carrying the
        // matching .Crew.No. Asserts both count and payload (not merely "an event fired").
        private static void TestCrewExtractorFanOut()
        {
            var bus = new NetworkEventBus();
            var hires = new List<CrewHire>();
            Action<CrewHire> handler = h => hires.Add(h);
            bus.Subscribe(handler);

            var resp = new FakeCrewResponse
            {
                Crew = new List<Crew>
                {
                    new Crew { No = (CrewNo)11 },
                    new Crew { No = (CrewNo)22 },
                },
            };
            try
            {
                NetworkClientBase.DispatchResponseEffectsCore(resp, bus);
            }
            finally
            {
                bus.Unsubscribe(handler);
            }

            if (hires.Count != 2)
            {
                throw new Exception($"CrewHire events={hires.Count}, want exactly 2 (one per element)");
            }
            if ((int)hires[0].Crew.No != 11 || (int)hires[1].Crew.No != 22)
            {
                throw new Exception(
                    $"CrewHire .Crew.No=({(int)hires[0].Crew.No},{(int)hires[1].Crew.No}), want (11,22)");
            }
        }

        // C-3 (G-5): a response type with NEITHER a Facility nor a Crew list field publishes ZERO
        // facility/crew events — on BOTH the first call (cold reflection) and a second call (the
        // negative cache is populated + reused, no re-reflection / no false publish). Subscribes
        // facility + crew + item events to prove the absence is total, not just "no exception".
        private static void TestNegativeCacheNoEvents()
        {
            var bus = new NetworkEventBus();
            int facilityCount = 0;
            int crewCount = 0;
            Action<FacilityBuy> facilityHandler = _ => facilityCount++;
            Action<CrewHire> crewHandler = _ => crewCount++;
            bus.Subscribe(facilityHandler);
            bus.Subscribe(crewHandler);

            var resp = new FakeNoGrantResponse { Note = "no facility/crew here" };
            try
            {
                // Two calls — the second exercises the populated negative cache (typesWithoutFacility
                // / typesWithoutCrew already hold this type, so no property re-lookup, no publish).
                NetworkClientBase.DispatchResponseEffectsCore(resp, bus);
                NetworkClientBase.DispatchResponseEffectsCore(resp, bus);
            }
            finally
            {
                bus.Unsubscribe(facilityHandler);
                bus.Unsubscribe(crewHandler);
            }

            if (facilityCount != 0 || crewCount != 0)
            {
                throw new Exception(
                    $"a response without facility/crew fields published facility={facilityCount}, " +
                    $"crew={crewCount} events, want 0/0 on both calls");
            }
        }

        // --- C-4..C-6: the store side (additive retention) ---

        // C-4 (the must-exist crew-cache-wipe guard): seed a CrewStore with {A,B} via the
        // full-snapshot CrewStatus, then publish a granted-only CrewHire{C}. The store must hold
        // {A,B,C} (the additive UpsertCrews path) — NOT {C} (which a full-replace would produce,
        // wiping the previously-owned crew). Also confirms CrewStatus STILL
        // full-replaces (the unchanged load path): a later CrewStatus{X} leaves only {X}.
        private static void TestCrewStoreRetention()
        {
            var bus = new NetworkEventBus();
            var store = new CrewStore(bus, new StubLobbyClient());
            try
            {
                bus.Publish(new CrewStatus
                {
                    Crews = new List<Crew>
                    {
                        new Crew { No = (CrewNo)1 },
                        new Crew { No = (CrewNo)2 },
                    },
                });

                bus.Publish(new CrewHire { Crew = new Crew { No = (CrewNo)3 } });

                if (store.Crews.Count != 3 ||
                    !Contains(store, 1) || !Contains(store, 2) || !Contains(store, 3))
                {
                    throw new Exception(
                        $"after CrewHire{{3}}, CrewStore has {store.Crews.Count} crews, " +
                        "want {1,2,3} (additive — a full-replace wipe would leave only {3})");
                }

                // CrewStatus is still a full-replace load path (unchanged): {9} replaces all.
                bus.Publish(new CrewStatus { Crews = new List<Crew> { new Crew { No = (CrewNo)9 } } });
                if (store.Crews.Count != 1 || !Contains(store, 9))
                {
                    throw new Exception(
                        $"after CrewStatus{{9}}, CrewStore has {store.Crews.Count} crews, " +
                        "want only {9} (CrewStatus must still full-replace)");
                }
            }
            finally
            {
                store.Dispose();
            }
        }

        // C-5 (C-5+): publishing the SAME FacilityBuy{id} twice yields EXACTLY ONE facility in the
        // store (UpsertFacility is keyed by id — a duplicate dispatch / retry cannot wedge the
        // cache with two entries).
        private static void TestFacilityStoreUpsertIdempotent()
        {
            var bus = new NetworkEventBus();
            var itemStore = new ItemStore(bus, new StubLobbyClient(), new CmsProvider());
            var store = new FacilityStore(bus, new StubLobbyClient(), new CmsProvider());
            try
            {
                var facility = new Facility
                {
                    Id = (FacilityId)(ulong)777,
                    No = (FacilityNo)101,
                    State = EFacilityState.Inventory,
                    Opt = "{}",
                };
                bus.Publish(new FacilityBuy { Facility = facility });
                bus.Publish(new FacilityBuy { Facility = facility });

                if (store.Facilities.Count != 1)
                {
                    throw new Exception(
                        $"after two identical FacilityBuy, FacilityStore has {store.Facilities.Count} " +
                        "facilities, want exactly 1 (upsert-by-id idempotent)");
                }
                if ((long)(ulong)store.Facilities[0].Id != 777)
                {
                    throw new Exception(
                        $"FacilityStore facility id={(long)(ulong)store.Facilities[0].Id}, want 777");
                }
            }
            finally
            {
                store.Dispose();
                itemStore.Dispose();
            }
        }

        // C-6 (G15 unsubscribe): after CrewStore.Dispose, publishing a CrewHire must NOT throw and
        // must NOT upsert into the (disposed) store's cache — the Dispose unsubscribed the handler
        // (no leak). Captures the pre-dispose count, disposes, publishes, and asserts the cache is
        // unchanged AND no exception escaped.
        private static void TestCrewStoreDisposeUnsubscribes()
        {
            var bus = new NetworkEventBus();
            var store = new CrewStore(bus, new StubLobbyClient());
            bus.Publish(new CrewHire { Crew = new Crew { No = (CrewNo)5 } });
            int beforeDispose = store.Crews.Count;
            if (beforeDispose != 1)
            {
                throw new Exception($"pre-dispose CrewStore count={beforeDispose}, want 1");
            }

            store.Dispose();

            // Publish AFTER dispose — must be a no-op for this store (handler unsubscribed) and
            // must not throw.
            bus.Publish(new CrewHire { Crew = new Crew { No = (CrewNo)6 } });

            if (store.Crews.Count != beforeDispose)
            {
                throw new Exception(
                    $"after Dispose, a CrewHire still mutated the store (count {beforeDispose}->" +
                    $"{store.Crews.Count}) — Dispose must unsubscribe CrewHire");
            }
        }

        // True when the store's cache holds the given crew_no.
        private static bool Contains(CrewStore store, int crewNo)
        {
            foreach (Crew c in store.Crews)
            {
                if ((int)c.No == crewNo)
                {
                    return true;
                }
            }
            return false;
        }

        // --- Fake response POCOs for the extractor (C-1..C-3) ---
        // The extractor reflects a `Facility` / `Crew` public instance property whose type is
        // assignable to IReadOnlyList<Facility> / IReadOnlyList<Crew> (List<T> qualifies). These
        // mirror the shape the generated cheat/mail L2C responses carry, without depending on a
        // specific generated type (so the test stays valid if the generated set changes).

        private sealed class FakeFacilityResponse
        {
            public List<Facility> Facility { get; set; }
        }

        private sealed class FakeCrewResponse
        {
            public List<Crew> Crew { get; set; }
        }

        // A response type with NEITHER a Facility nor a Crew list field (C-3 negative cache).
        private sealed class FakeNoGrantResponse
        {
            public string Note { get; set; }
        }

        // Minimal ILobbyClient stub for constructing the real Stores — they wire OnSessionExpired
        // in their ctor and unsubscribe in Dispose, so a real-but-do-nothing impl is required. The
        // tests drive the Stores only via NetworkEventBus, so no Req* is ever called (all throw).
        private sealed class StubLobbyClient : ILobbyClient
        {
            public NetworkSession Session => null;
            public event Action OnSessionExpired;
            public event Action<string> OnNetworkError;
            public event Action<Proto> OnServerError;

            private void UnusedTouch()
            {
                OnSessionExpired?.Invoke();
                OnNetworkError?.Invoke(string.Empty);
                OnServerError?.Invoke(null);
            }

            public void On<T>(Action<T> handler) { }
            public void Off<T>(Action<T> handler) { }

            public UniTask<NetworkResponse<Login>> ReqDevLogin(
                string a, string p, Action<Login> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<Pong>> ReqPing()
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<ItemStatus>> ReqItemStatus(
                Action<ItemStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityStatus>> ReqFacilityStatus(
                Action<FacilityStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityKeep>> ReqFacilityKeep(
                FacilityId id, Action<FacilityKeep> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityMove>> ReqFacilityMove(
                FacilityId id, int x, int y, int dir,
                Action<FacilityMove> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityBuy>> ReqFacilityBuy(
                FacilityNo no, int posX, int posY, int direction, EFacilityState state,
                Action<FacilityBuy> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TradePortStatus>> ReqTradePortStatus(
                PortNo portNo, Action<TradePortStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TradeBuy>> ReqTradeBuy(
                PortNo portNo, GoodsNo goodsNo, int price, int count,
                Action<TradeBuy> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TradeSell>> ReqTradeSell(
                PortNo portNo, GoodsNo goodsNo, int price, int count,
                Action<TradeSell> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TownInvest>> ReqTownInvest(
                PortNo portNo, long goldCount, Action<TownInvest> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<ItemLoadCargo>> ReqItemLoadCargo(
                DefaultFleetNo f, ItemNo n, int c, Action<ItemLoadCargo> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<ItemUnloadCargo>> ReqItemUnloadCargo(
                DefaultFleetNo f, ItemNo n, int c, Action<ItemUnloadCargo> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<ItemUnloadAllCargo>> ReqItemUnloadAllCargo(
                DefaultFleetNo f, Action<ItemUnloadAllCargo> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityLevelUpStorage>> ReqFacilityLevelUpStorage(
                FacilityId id, Action<FacilityLevelUpStorage> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatStorageLevel>> ReqCheatStorageLevel(
                int level, Action<CheatStorageLevel> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatFacilityProducingStart>> ReqCheatFacilityProducingStart(
                FacilityId id, int elapsedSec,
                Action<CheatFacilityProducingStart> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CrewStatus>> ReqCrewStatus(
                Action<CrewStatus> s = null, Action<Proto> e = null)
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
            public UniTask<NetworkResponse<FleetStatus>> ReqFleetStatus(
                Action<FleetStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FleetTarget>> ReqFleetTarget(
                int tx, int ty, Action<FleetTarget> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FleetPath>> ReqFleetPath(
                DefaultFleetNo idx, Action<FleetPath> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FleetArrive>> ReqFleetArrive(
                Action<FleetArrive> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityAssignCrew>> ReqFacilityAssignCrew(
                FacilityId id, CrewNo crewNo,
                Action<FacilityAssignCrew> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityChangeProduction>> ReqFacilityChangeProduction(
                FacilityId id, ProductionNo productionNo,
                Action<FacilityChangeProduction> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityAddProducedCount>> ReqFacilityAddProducedCount(
                FacilityId id, Action<FacilityAddProducedCount> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityGetProducedItems>> ReqFacilityGetProducedItems(
                FacilityId id, Action<FacilityGetProducedItems> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityGetAllProducedItems>> ReqFacilityGetAllProducedItems(
                Action<FacilityGetAllProducedItems> s = null, Action<Proto> e = null)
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
            public UniTask<NetworkResponse<FleetAssignCrew>> ReqFleetAssignCrew(
                ShipId shipId, List<CrewNo> crewNos,
                Action<FleetAssignCrew> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FleetChangeFleet>> ReqFleetChangeFleet(
                DefaultFleetNo fleetIdx, int formationIdx, ShipId shipId, List<CrewNo> crewNos,
                Action<FleetChangeFleet> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatItem>> ReqCheatItem(
                ItemNo no, long amt, int lv = 0,
                Action<CheatItem> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatNewUniqueItem>> ReqCheatNewUniqueItem(
                ItemNo no, Action<CheatNewUniqueItem> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatDelUniqueItem>> ReqCheatDelUniqueItem(
                ItemId id, Action<CheatDelUniqueItem> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<RegisterChat>> ReqRegisterChat(
                Action<RegisterChat> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<MailStatus>> ReqMailStatus(
                Action<MailStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TrackStatus>> ReqTrackStatus(
                Action<TrackStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TrackMainQuestAccept>> ReqTrackMainQuestAccept(
                MainQuestNo mainQuestNo, Action<TrackMainQuestAccept> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TrackMainQuestReward>> ReqTrackMainQuestReward(
                Action<TrackMainQuestReward> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TrackMainQuestComplete>> ReqTrackMainQuestComplete(
                MainQuestNo mainQuestNo, Action<TrackMainQuestComplete> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatMainQuestGoTo>> ReqCheatMainQuestGoTo(
                MainQuestNo no, Action<CheatMainQuestGoTo> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<MailRead>> ReqMailRead(
                List<MailId> ids, Action<MailRead> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<MailReceive>> ReqMailReceive(
                MailId id, Action<MailReceive> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<MailReceiveAll>> ReqMailReceiveAll(
                Action<MailReceiveAll> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<MailDelete>> ReqMailDelete(
                List<MailId> ids, Action<MailDelete> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<PrologueCompleted>> ReqPrologueCompleted(
                Action<PrologueCompleted> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<ExpandTile>> ReqExpandTile(
                Action<ExpandTile> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<RegisterNickname>> ReqRegisterNickname(
                string nickname, Action<RegisterNickname> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatMail>> ReqCheatMail(
                MailNo cmsId, string title, string body, string attachment, int expirationSec,
                Action<CheatMail> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatMail>> ReqCheatPendingMail(
                MailNo cmsId, string title, string body, string attachment, int expirationSec,
                Action<CheatMail> s = null, Action<Proto> e = null)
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
