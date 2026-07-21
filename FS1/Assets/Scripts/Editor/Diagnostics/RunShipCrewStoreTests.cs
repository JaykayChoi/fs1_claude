using System;
using System.Collections.Generic;
using System.Linq;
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
    // Ship and crew assignment store tests — verifies that FleetStore, FacilityStore, and
    // CrewStore correctly handle the two assignment response packets:
    //
    //   FacilityAssignCrew: List<Facility> Facilities + List<Crew> Crews
    //     → FacilityStore upserts every Facility by Id (target + displaced source).
    //     → CrewStore upserts every Crew by No (both assigned + unassigned entries).
    //
    //   FleetAssignCrew: List<Ship> Ships + List<Crew> Crews
    //     → FleetStore upserts every Ship by Id (target + roster losers).
    //     → CrewStore upserts every Crew by No.
    //
    // These are pure synchronous store-layer tests (no backend, no DB). Each test
    // constructs the stores, publishes a crafted packet on NetworkEventBus, and asserts
    // the observed state — the same pattern as RunStoreLifecycleTests.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run ShipCrewStore Tests" 또는
    //   unity-cli menu "FS1/Test/Run ShipCrewStore Tests"
    public static class RunShipCrewStoreTests
    {
        [MenuItem("FS1/Test/Run ShipCrewStore Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== ShipCrewStore 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // --- FacilityStore + FacilityAssignCrew ---

            Run("FacilityStore: FacilityAssignCrew → Facilities upserted by Id",
                TestFacilityStoreUpsertFromFacilityAssignCrew, ref passed, ref failed);
            Run("FacilityStore: FacilityAssignCrew upserts into existing map (no duplicate)",
                TestFacilityStoreAssignCrewNoSingleEntry, ref passed, ref failed);

            // --- CrewStore + FacilityAssignCrew ---

            Run("CrewStore: FacilityAssignCrew.Crews → crews upserted by No",
                TestCrewStoreUpsertFromFacilityAssignCrew, ref passed, ref failed);

            // --- FleetStore + FleetStatus ---

            Run("FleetStore: FleetStatus.Ships → full replace (ship map rebuilt)",
                TestFleetStoreFleetStatusSetsShips, ref passed, ref failed);

            // --- FleetStore + FleetAssignCrew ---

            Run("FleetStore: FleetAssignCrew.Ships → ships upserted by Id",
                TestFleetStoreUpsertFromFleetAssignCrew, ref passed, ref failed);
            Run("FleetStore: FleetAssignCrew updates existing ship roster in map",
                TestFleetStoreAssignCrewUpdatesRoster, ref passed, ref failed);

            // --- CrewStore + FleetAssignCrew ---

            Run("CrewStore: FleetAssignCrew.Crews → crews upserted by No",
                TestCrewStoreUpsertFromFleetAssignCrew, ref passed, ref failed);

            Debug.Log($"=== ShipCrewStore 테스트 완료: {passed} passed, {failed} failed ===");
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

        // --- FacilityStore + FacilityAssignCrew ---

        // FacilityAssignCrew carries a list of affected facilities (target + displaced
        // source, each with the new AssignedCrewNo). FacilityStore must upsert each by Id
        // so the map reflects the new assignment without a full FacilityStatus reload.
        private static void TestFacilityStoreUpsertFromFacilityAssignCrew()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new FacilityStore(
                bus, lobby, new CmsProvider());

            // Seed an initial FacilityStatus so the map has existing entries.
            bus.Publish(new FacilityStatus
            {
                Facilities = new List<Facility>
                {
                    new Facility { Id = new FacilityId(1), No = new FacilityNo(10), AssignedCrewNo = new CrewNo(0) },
                    new Facility { Id = new FacilityId(2), No = new FacilityNo(10), AssignedCrewNo = new CrewNo(0) },
                },
            });
            if (store.Facilities.Count != 2)
            {
                throw new Exception($"Seed: Facilities.Count={store.Facilities.Count}, want 2");
            }

            // Publish FacilityAssignCrew: facility 1 gains crew, facility 2 loses crew.
            bus.Publish(new FacilityAssignCrew
            {
                Facilities = new List<Facility>
                {
                    new Facility { Id = new FacilityId(1), No = new FacilityNo(10), AssignedCrewNo = new CrewNo(2) },
                    new Facility { Id = new FacilityId(2), No = new FacilityNo(10), AssignedCrewNo = new CrewNo(0) },
                },
                Crews = new List<Crew>
                {
                    new Crew { No = new CrewNo(2), AssignedId = new Ui64Id(1) },
                },
            });

            Facility fac1 = store.Facilities.FirstOrDefault(f => (ulong)f.Id == 1UL);
            if (fac1 == null)
            {
                throw new Exception("FacilityStore has no entry for facilityId=1 after FacilityAssignCrew");
            }
            if ((int)fac1.AssignedCrewNo != 2)
            {
                throw new Exception(
                    $"facilityId=1 AssignedCrewNo={(int)fac1.AssignedCrewNo}, want 2");
            }

            Facility fac2 = store.Facilities.FirstOrDefault(f => (ulong)f.Id == 2UL);
            if (fac2 == null)
            {
                throw new Exception("FacilityStore has no entry for facilityId=2 after FacilityAssignCrew");
            }
            if ((int)fac2.AssignedCrewNo != 0)
            {
                throw new Exception(
                    $"facilityId=2 AssignedCrewNo={(int)fac2.AssignedCrewNo}, want 0 (displaced)");
            }
        }

        // Upsert must not duplicate entries in the Facilities list — after an assign on
        // a facility that was already in the map, the count must remain unchanged.
        private static void TestFacilityStoreAssignCrewNoSingleEntry()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new FacilityStore(
                bus, lobby, new CmsProvider());

            bus.Publish(new FacilityStatus
            {
                Facilities = new List<Facility>
                {
                    new Facility { Id = new FacilityId(1), No = new FacilityNo(10) },
                },
            });
            int countBefore = store.Facilities.Count;

            // Upsert the same facility via FacilityAssignCrew — count must stay at 1.
            bus.Publish(new FacilityAssignCrew
            {
                Facilities = new List<Facility>
                {
                    new Facility { Id = new FacilityId(1), No = new FacilityNo(10), AssignedCrewNo = new CrewNo(3) },
                },
                Crews = new List<Crew>(),
            });
            int countAfter = store.Facilities.Count;

            if (countAfter != countBefore)
            {
                throw new Exception(
                    $"Facilities.Count changed after FacilityAssignCrew upsert: " +
                    $"before={countBefore}, after={countAfter} (upsert created a duplicate)");
            }
        }

        // --- CrewStore + FacilityAssignCrew ---

        // FacilityAssignCrew.Crews carries the updated assignment state of every affected
        // crew. CrewStore.HandleFacilityAssignCrew must upsert each by No.
        private static void TestCrewStoreUpsertFromFacilityAssignCrew()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new CrewStore(bus, lobby);

            // Pre-seed two crews via CrewStatus.
            bus.Publish(new CrewStatus
            {
                Crews = new List<Crew>
                {
                    new Crew { No = new CrewNo(1), AssignedId = new Ui64Id(0) },
                    new Crew { No = new CrewNo(2), AssignedId = new Ui64Id(0) },
                },
            });
            if (store.Crews.Count != 2)
            {
                throw new Exception($"Seed: Crews.Count={store.Crews.Count}, want 2");
            }

            // FacilityAssignCrew updates crew No=2's assignment.
            bus.Publish(new FacilityAssignCrew
            {
                Facilities = new List<Facility>(),
                Crews = new List<Crew>
                {
                    new Crew { No = new CrewNo(2), AssignedId = new Ui64Id(42) },
                },
            });

            // Crew No=2 must now reflect the new assignment.
            Crew crew2 = store.Crews.FirstOrDefault(c => (int)c.No == 2);
            if (crew2 == null)
            {
                throw new Exception("CrewStore has no crew No=2 after FacilityAssignCrew");
            }
            if ((ulong)crew2.AssignedId != 42UL)
            {
                throw new Exception(
                    $"Crew No=2 AssignedId={(ulong)crew2.AssignedId}, want 42");
            }
        }

        // --- FleetStore + FleetStatus ---

        // FleetStatus.Ships is a full replace — publishing it must populate FleetStore.Ships
        // with exactly the carried entries, keyed by ShipId.
        private static void TestFleetStoreFleetStatusSetsShips()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new FleetStore(bus, lobby);

            bus.Publish(new FleetStatus
            {
                Fleets = new List<Fleet>(),
                Ships = new List<Ship>
                {
                    new Ship
                    {
                        Id = new ShipId(1), No = new ShipNo(1), FleetIdx = 1,
                        AssignedCrewNos = new List<CrewNo>(),
                    },
                    new Ship
                    {
                        Id = new ShipId(2), No = new ShipNo(1), FleetIdx = 2,
                        AssignedCrewNos = new List<CrewNo>(),
                    },
                },
            });

            if (store.Ships.Count != 2)
            {
                throw new Exception(
                    $"FleetStore.Ships.Count={store.Ships.Count}, want 2 after FleetStatus");
            }

            Ship ship1 = store.Ships.FirstOrDefault(s => (ulong)s.Id == 1UL);
            if (ship1 == null)
            {
                throw new Exception("FleetStore has no entry for shipId=1 after FleetStatus");
            }
        }

        // --- FleetStore + FleetAssignCrew ---

        // FleetAssignCrew.Ships carries every ship whose roster changed (target + losers).
        // FleetStore must upsert each by ShipId.
        private static void TestFleetStoreUpsertFromFleetAssignCrew()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new FleetStore(bus, lobby);

            // Seed two ships via FleetStatus.
            bus.Publish(new FleetStatus
            {
                Fleets = new List<Fleet>(),
                Ships = new List<Ship>
                {
                    new Ship { Id = new ShipId(10), No = new ShipNo(1), AssignedCrewNos = new List<CrewNo>() },
                    new Ship { Id = new ShipId(20), No = new ShipNo(1), AssignedCrewNos = new List<CrewNo>() },
                },
            });
            if (store.Ships.Count != 2)
            {
                throw new Exception($"Seed: Ships.Count={store.Ships.Count}, want 2");
            }

            // FleetAssignCrew: ship 10 gains crew, ship 20 loses crew.
            bus.Publish(new FleetAssignCrew
            {
                Ships = new List<Ship>
                {
                    new Ship { Id = new ShipId(10), No = new ShipNo(1), AssignedCrewNos = new List<CrewNo> { new CrewNo(1) } },
                    new Ship { Id = new ShipId(20), No = new ShipNo(1), AssignedCrewNos = new List<CrewNo>() },
                },
                Crews = new List<Crew>
                {
                    new Crew { No = new CrewNo(1), AssignedId = new Ui64Id(10) },
                },
            });

            Ship ship10 = store.Ships.FirstOrDefault(s => (ulong)s.Id == 10UL);
            if (ship10 == null)
            {
                throw new Exception("FleetStore has no entry for shipId=10 after FleetAssignCrew");
            }
            if (ship10.AssignedCrewNos == null || ship10.AssignedCrewNos.Count != 1)
            {
                throw new Exception(
                    $"ship10 AssignedCrewNos.Count={ship10.AssignedCrewNos?.Count}, want 1");
            }
            if ((int)ship10.AssignedCrewNos[0] != 1)
            {
                throw new Exception(
                    $"ship10 AssignedCrewNos[0]={(int)ship10.AssignedCrewNos[0]}, want 1");
            }

            Ship ship20 = store.Ships.FirstOrDefault(s => (ulong)s.Id == 20UL);
            if (ship20 == null)
            {
                throw new Exception("FleetStore has no entry for shipId=20 after FleetAssignCrew");
            }
            if (ship20.AssignedCrewNos != null && ship20.AssignedCrewNos.Count != 0)
            {
                throw new Exception(
                    $"ship20 AssignedCrewNos.Count={ship20.AssignedCrewNos?.Count}, want 0 (cleared)");
            }
        }

        // Upsert via FleetAssignCrew must update the in-map entry for a ship already
        // present from a prior FleetStatus — the updated roster replaces the old one and
        // the Ships.Count must remain the same (no duplicate entry).
        private static void TestFleetStoreAssignCrewUpdatesRoster()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new FleetStore(bus, lobby);

            bus.Publish(new FleetStatus
            {
                Fleets = new List<Fleet>(),
                Ships = new List<Ship>
                {
                    new Ship { Id = new ShipId(5), No = new ShipNo(1), AssignedCrewNos = new List<CrewNo>() },
                },
            });
            int countBefore = store.Ships.Count;

            bus.Publish(new FleetAssignCrew
            {
                Ships = new List<Ship>
                {
                    new Ship { Id = new ShipId(5), No = new ShipNo(1), AssignedCrewNos = new List<CrewNo> { new CrewNo(1) } },
                },
                Crews = new List<Crew>(),
            });
            int countAfter = store.Ships.Count;

            if (countAfter != countBefore)
            {
                throw new Exception(
                    $"Ships.Count changed after FleetAssignCrew upsert: " +
                    $"before={countBefore}, after={countAfter} (upsert created a duplicate)");
            }

            Ship ship5 = store.Ships.FirstOrDefault(s => (ulong)s.Id == 5UL);
            if (ship5 == null || ship5.AssignedCrewNos == null || ship5.AssignedCrewNos.Count != 1)
            {
                throw new Exception(
                    $"ship5 AssignedCrewNos not updated after FleetAssignCrew upsert " +
                    $"(count={ship5?.AssignedCrewNos?.Count})");
            }
        }

        // --- CrewStore + FleetAssignCrew ---

        // FleetAssignCrew.Crews carries every crew whose assignment changed. CrewStore must
        // upsert each by No — the same path as HandleFacilityAssignCrew.
        private static void TestCrewStoreUpsertFromFleetAssignCrew()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new CrewStore(bus, lobby);

            bus.Publish(new CrewStatus
            {
                Crews = new List<Crew>
                {
                    new Crew { No = new CrewNo(1), AssignedId = new Ui64Id(0) },
                },
            });
            if (store.Crews.Count != 1)
            {
                throw new Exception($"Seed: Crews.Count={store.Crews.Count}, want 1");
            }

            // FleetAssignCrew gives crew No=1 a ship assignment.
            bus.Publish(new FleetAssignCrew
            {
                Ships = new List<Ship>(),
                Crews = new List<Crew>
                {
                    new Crew { No = new CrewNo(1), AssignedId = new Ui64Id(99) },
                },
            });

            Crew crew1 = store.Crews.FirstOrDefault(c => (int)c.No == 1);
            if (crew1 == null)
            {
                throw new Exception("CrewStore has no crew No=1 after FleetAssignCrew");
            }
            if ((ulong)crew1.AssignedId != 99UL)
            {
                throw new Exception(
                    $"Crew No=1 AssignedId={(ulong)crew1.AssignedId}, want 99");
            }
        }

        // --- Stub ---

        // Minimum ILobbyClient stub: only OnSessionExpired is meaningful here.
        // Any other method call fails loudly with NotImplementedException.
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
