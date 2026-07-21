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
    // 모든 Store 의 핵심 contract 검증 — Subscribe/Unsubscribe 라이프사이클 + 세션
    // 만료 시 상태 clear. VContainer teardown 시 메모리/이벤트 leak 방지의 핵심 가드.
    //
    // 검증 패턴 (각 Store 별 동일):
    //   1. 응답 이벤트 publish → store state 반영
    //   2. lobby.OnSessionExpired raise → store state cleared
    //   3. Dispose → 후속 이벤트 publish 시 state 변경 없음 (Unsubscribe 가 잘 작동)
    //
    // 실행: "FS1/Test/Run Store Lifecycle Tests" 또는
    //   unity-cli exec "FS1.Editor.Diagnostics.RunStoreLifecycleTests.RunAllTests();"
    public static class RunStoreLifecycleTests
    {
        [MenuItem("FS1/Test/Run Store Lifecycle Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== Store Lifecycle 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            Run("AccountStore: Login event → LoginData 저장",
                TestAccountStoreLoginSets, ref passed, ref failed);
            Run("AccountStore: OnSessionExpired → LoginData clear",
                TestAccountStoreSessionExpiredClears, ref passed, ref failed);
            Run("AccountStore: Dispose 후 event 발행 → state 변경 없음",
                TestAccountStoreDisposeUnsubscribes, ref passed, ref failed);

            Run("ItemStore: ItemStatus event → items 저장",
                TestItemStoreStatusSets, ref passed, ref failed);
            Run("ItemStore: OnSessionExpired → items clear",
                TestItemStoreSessionExpiredClears, ref passed, ref failed);
            Run("ItemStore: Dispose 후 event 발행 → state 변경 없음",
                TestItemStoreDisposeUnsubscribes, ref passed, ref failed);

            Run("FacilityStore: FacilityStatus event → facilities 저장",
                TestFacilityStoreStatusSets, ref passed, ref failed);
            Run("FacilityStore: OnSessionExpired → facilities clear",
                TestFacilityStoreSessionExpiredClears, ref passed, ref failed);
            Run("FacilityStore: Dispose 후 event 발행 → state 변경 없음",
                TestFacilityStoreDisposeUnsubscribes, ref passed, ref failed);

            Run("CrewStore: CrewStatus event → crews 저장",
                TestCrewStoreStatusSets, ref passed, ref failed);
            Run("CrewStore: OnSessionExpired → crews clear",
                TestCrewStoreSessionExpiredClears, ref passed, ref failed);
            Run("CrewStore: Dispose 후 event 발행 → state 변경 없음",
                TestCrewStoreDisposeUnsubscribes, ref passed, ref failed);

            Run("FleetStore: FleetStatus event → fleets 저장",
                TestFleetStoreStatusSets, ref passed, ref failed);
            Run("FleetStore: OnSessionExpired → fleets clear",
                TestFleetStoreSessionExpiredClears, ref passed, ref failed);
            Run("FleetStore: Dispose 후 event 발행 → state 변경 없음",
                TestFleetStoreDisposeUnsubscribes, ref passed, ref failed);

            Run("FleetStore (ships): FleetStatus event → ships 저장",
                TestShipStoreStatusSets, ref passed, ref failed);
            Run("FleetStore (ships): OnSessionExpired → ships clear",
                TestShipStoreSessionExpiredClears, ref passed, ref failed);
            Run("FleetStore (ships): Dispose 후 event 발행 → state 변경 없음",
                TestShipStoreDisposeUnsubscribes, ref passed, ref failed);

            Debug.Log($"=== Store Lifecycle 테스트 완료: {passed} passed, {failed} failed ===");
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

        // --- AccountStore ---

        private static void TestAccountStoreLoginSets()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new AccountStore(bus, lobby);
            var login = new Login { Nickname = "Alice" };
            bus.Publish(login);
            if (store.LoginData != login)
            {
                throw new Exception("LoginData not set after Login event publish");
            }
            if (store.Nickname != "Alice")
            {
                throw new Exception($"Nickname={store.Nickname}, want Alice");
            }
        }

        private static void TestAccountStoreSessionExpiredClears()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new AccountStore(bus, lobby);
            bus.Publish(new Login { Nickname = "Bob" });
            if (!store.IsLoggedIn)
            {
                throw new Exception("IsLoggedIn=false after Login publish");
            }
            lobby.RaiseOnSessionExpired();
            if (store.IsLoggedIn)
            {
                throw new Exception("IsLoggedIn=true after OnSessionExpired, want false");
            }
        }

        private static void TestAccountStoreDisposeUnsubscribes()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            var store = new AccountStore(bus, lobby);
            bus.Publish(new Login { Nickname = "Pre" });
            store.Dispose();
            // Dispose 후 publish — handler 가 unsubscribed 되었으면 LoginData 변경 없음.
            bus.Publish(new Login { Nickname = "Post" });
            if (store.Nickname == "Post")
            {
                throw new Exception("Nickname updated after Dispose — Unsubscribe failed");
            }
            // OnSessionExpired 도 -= 됐는지 — raise 해도 state 변경 없어야.
            // LoginData 가 "Pre" 인 상태에서 OnSessionExpired raise 했을 때 clear 되면 안 됨.
            lobby.RaiseOnSessionExpired();
            if (!store.IsLoggedIn || store.Nickname != "Pre")
            {
                throw new Exception($"OnSessionExpired after Dispose cleared state — Nickname={store.Nickname}, IsLoggedIn={store.IsLoggedIn}");
            }
        }

        // --- ItemStore ---

        private static void TestItemStoreStatusSets()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new ItemStore(bus, lobby, new CmsProvider());
            var status = new ItemStatus
            {
                Items = new List<Item> { new Item { Id = new ItemId(1), Amount = new I64Id(10) } },
            };
            bus.Publish(status);
            if (store.Items.Count != 1)
            {
                throw new Exception($"Items.Count={store.Items.Count}, want 1");
            }
        }

        private static void TestItemStoreSessionExpiredClears()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new ItemStore(bus, lobby, new CmsProvider());
            bus.Publish(new ItemStatus
            {
                Items = new List<Item> { new Item { Id = new ItemId(1), Amount = new I64Id(5) } },
            });
            lobby.RaiseOnSessionExpired();
            if (store.Items.Count != 0)
            {
                throw new Exception($"Items.Count={store.Items.Count} after OnSessionExpired, want 0");
            }
        }

        private static void TestItemStoreDisposeUnsubscribes()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            var store = new ItemStore(bus, lobby, new CmsProvider());
            bus.Publish(new ItemStatus
            {
                Items = new List<Item> { new Item { Id = new ItemId(1), Amount = new I64Id(7) } },
            });
            int preCount = store.Items.Count;
            store.Dispose();
            // Dispose 후 publish — items 변경 없음.
            bus.Publish(new ItemStatus
            {
                Items = new List<Item>
                {
                    new Item { Id = new ItemId(2), Amount = new I64Id(99) },
                    new Item { Id = new ItemId(3), Amount = new I64Id(99) },
                },
            });
            if (store.Items.Count != preCount)
            {
                throw new Exception($"Items.Count changed after Dispose: pre={preCount}, post={store.Items.Count}");
            }
        }

        // --- FacilityStore ---

        private static void TestFacilityStoreStatusSets()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new FacilityStore(
                bus, lobby, new CmsProvider());
            bus.Publish(new FacilityStatus
            {
                Facilities = new List<Facility> { new Facility { Id = new FacilityId(1), No = new FacilityNo(100) } },
            });
            if (store.Facilities.Count != 1)
            {
                throw new Exception($"Facilities.Count={store.Facilities.Count}, want 1");
            }
        }

        private static void TestFacilityStoreSessionExpiredClears()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new FacilityStore(
                bus, lobby, new CmsProvider());
            bus.Publish(new FacilityStatus
            {
                Facilities = new List<Facility> { new Facility { Id = new FacilityId(1), No = new FacilityNo(100) } },
            });
            lobby.RaiseOnSessionExpired();
            if (store.Facilities.Count != 0)
            {
                throw new Exception($"Facilities.Count={store.Facilities.Count} after OnSessionExpired, want 0");
            }
        }

        private static void TestFacilityStoreDisposeUnsubscribes()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            var store = new FacilityStore(
                bus, lobby, new CmsProvider());
            bus.Publish(new FacilityStatus
            {
                Facilities = new List<Facility> { new Facility { Id = new FacilityId(1), No = new FacilityNo(100) } },
            });
            int preCount = store.Facilities.Count;
            store.Dispose();
            bus.Publish(new FacilityStatus
            {
                Facilities = new List<Facility>
                {
                    new Facility { Id = new FacilityId(2), No = new FacilityNo(200) },
                    new Facility { Id = new FacilityId(3), No = new FacilityNo(300) },
                },
            });
            if (store.Facilities.Count != preCount)
            {
                throw new Exception($"Facilities.Count changed after Dispose: pre={preCount}, post={store.Facilities.Count}");
            }
        }

        // --- CrewStore ---

        private static void TestCrewStoreStatusSets()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new CrewStore(bus, lobby);
            bus.Publish(new CrewStatus
            {
                Crews = new List<Crew> { new Crew { No = new CrewNo(1) } },
            });
            if (store.Crews.Count != 1)
            {
                throw new Exception($"Crews.Count={store.Crews.Count}, want 1");
            }
        }

        private static void TestCrewStoreSessionExpiredClears()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new CrewStore(bus, lobby);
            bus.Publish(new CrewStatus
            {
                Crews = new List<Crew> { new Crew { No = new CrewNo(1) } },
            });
            lobby.RaiseOnSessionExpired();
            if (store.Crews.Count != 0)
            {
                throw new Exception($"Crews.Count={store.Crews.Count} after OnSessionExpired, want 0");
            }
        }

        private static void TestCrewStoreDisposeUnsubscribes()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            var store = new CrewStore(bus, lobby);
            bus.Publish(new CrewStatus
            {
                Crews = new List<Crew> { new Crew { No = new CrewNo(1) } },
            });
            int preCount = store.Crews.Count;
            store.Dispose();
            bus.Publish(new CrewStatus
            {
                Crews = new List<Crew>
                {
                    new Crew { No = new CrewNo(2) },
                    new Crew { No = new CrewNo(3) },
                },
            });
            if (store.Crews.Count != preCount)
            {
                throw new Exception($"Crews.Count changed after Dispose: pre={preCount}, post={store.Crews.Count}");
            }
        }

        // --- FleetStore ---

        private static void TestFleetStoreStatusSets()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new FleetStore(bus, lobby);
            bus.Publish(new FleetStatus
            {
                Fleets = new List<Fleet> { new Fleet { No = new DefaultFleetNo(1) } },
            });
            if (store.Fleets.Count != 1)
            {
                throw new Exception($"Fleets.Count={store.Fleets.Count}, want 1");
            }
        }

        private static void TestFleetStoreSessionExpiredClears()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new FleetStore(bus, lobby);
            bus.Publish(new FleetStatus
            {
                Fleets = new List<Fleet> { new Fleet { No = new DefaultFleetNo(1) } },
            });
            lobby.RaiseOnSessionExpired();
            if (store.Fleets.Count != 0)
            {
                throw new Exception($"Fleets.Count={store.Fleets.Count} after OnSessionExpired, want 0");
            }
        }

        private static void TestFleetStoreDisposeUnsubscribes()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            var store = new FleetStore(bus, lobby);
            bus.Publish(new FleetStatus
            {
                Fleets = new List<Fleet> { new Fleet { No = new DefaultFleetNo(1) } },
            });
            int preCount = store.Fleets.Count;
            store.Dispose();
            bus.Publish(new FleetStatus
            {
                Fleets = new List<Fleet>
                {
                    new Fleet { No = new DefaultFleetNo(2) },
                    new Fleet { No = new DefaultFleetNo(3) },
                },
            });
            if (store.Fleets.Count != preCount)
            {
                throw new Exception($"Fleets.Count changed after Dispose: pre={preCount}, post={store.Fleets.Count}");
            }
        }

        // --- FleetStore (ships) ---

        // FleetStore.Ships is populated from FleetStatus.Ships (full replace). Verifies
        // the ship entries land in the store's Ships list after publish.
        private static void TestShipStoreStatusSets()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new FleetStore(bus, lobby);
            bus.Publish(new FleetStatus
            {
                Fleets = new List<Fleet>(),
                Ships = new List<Ship> { new Ship { Id = new ShipId(1), No = new ShipNo(1) } },
            });
            if (store.Ships.Count != 1)
            {
                throw new Exception($"Ships.Count={store.Ships.Count}, want 1");
            }
        }

        private static void TestShipStoreSessionExpiredClears()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            using var store = new FleetStore(bus, lobby);
            bus.Publish(new FleetStatus
            {
                Fleets = new List<Fleet>(),
                Ships = new List<Ship> { new Ship { Id = new ShipId(1), No = new ShipNo(1) } },
            });
            lobby.RaiseOnSessionExpired();
            if (store.Ships.Count != 0)
            {
                throw new Exception($"Ships.Count={store.Ships.Count} after OnSessionExpired, want 0");
            }
        }

        private static void TestShipStoreDisposeUnsubscribes()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            var store = new FleetStore(bus, lobby);
            bus.Publish(new FleetStatus
            {
                Fleets = new List<Fleet>(),
                Ships = new List<Ship> { new Ship { Id = new ShipId(1), No = new ShipNo(1) } },
            });
            int preCount = store.Ships.Count;
            store.Dispose();
            // Dispose 후 publish — ships 변경 없음.
            bus.Publish(new FleetStatus
            {
                Fleets = new List<Fleet>(),
                Ships = new List<Ship>
                {
                    new Ship { Id = new ShipId(2), No = new ShipNo(1) },
                    new Ship { Id = new ShipId(3), No = new ShipNo(1) },
                },
            });
            if (store.Ships.Count != preCount)
            {
                throw new Exception($"Ships.Count changed after Dispose: pre={preCount}, post={store.Ships.Count}");
            }
        }

        // --- Stub ---

        // ILobbyClient 의 minimum stub. 본 테스트가 사용하는 OnSessionExpired event 만
        // 의미 있고 그 외 메서드는 호출되지 않아야 — 호출되면 NotImplementedException
        // 으로 즉시 실패 알림.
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
                => throw new NotImplementedException("ReqDevLogin not used in store lifecycle tests");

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
