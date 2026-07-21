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
    // ItemStore 의 가장 복잡한 핵심 — diff merge / status upsert / status full replace
    // 의 의미론 검증. 클라 인벤토리 정합성의 회귀 가드.
    //
    // 검증 영역:
    //   - GetItemAmount: 같은 No 의 stack 들 sum
    //   - HandleItemStatus (L2C.ItemStatus, full inventory dump): 전체 list 교체
    //   - HandleItemDiff (delta event): add/merge/remove + Lv/Opt overwrite
    //   - HandleItemStatusEvent (embedded ItemStatus, per-Id Upsert): 부분 갱신
    //   - Defensive copy: packet 의 Item reference 가 store 의 long-lived cache 에
    //     누설되지 않음
    //
    // 실행: "FS1/Test/Run ItemStore Business Tests" 또는
    //   unity-cli exec "FS1.Editor.Diagnostics.RunItemStoreBusinessTests.RunAllTests();"
    public static class RunItemStoreBusinessTests
    {
        [MenuItem("FS1/Test/Run ItemStore Business Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== ItemStore Business 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            Run("GetItemAmount: 같은 No 의 여러 stack sum",
                TestGetItemAmountSumsAllStacks, ref passed, ref failed);
            Run("GetItemAmount: 매치 없을 시 0",
                TestGetItemAmountNoMatch, ref passed, ref failed);

            Run("ItemDiff: 새 Id 의 양수 amount → 추가",
                TestDiffAddsNewWhenPositive, ref passed, ref failed);
            Run("ItemDiff: 새 Id 의 0/음수 amount → 추가 안 함 (스킵)",
                TestDiffSkipsNewWhenZeroOrNegative, ref passed, ref failed);
            Run("ItemDiff: 기존 Id → amount 누적",
                TestDiffAccumulatesExisting, ref passed, ref failed);
            Run("ItemDiff: 누적 결과 0 → 제거",
                TestDiffRemovesWhenAccumulatesToZero, ref passed, ref failed);
            Run("ItemDiff: 누적 결과 음수 → underflow 로그 + 제거",
                TestDiffRemovesWhenAccumulatesNegative, ref passed, ref failed);
            Run("ItemDiff: Lv/Opt 무조건 overwrite (post-state)",
                TestDiffOverwritesLvOpt, ref passed, ref failed);

            Run("ItemStatus (full): 전체 list 교체 — 기존 미포함 item 제거",
                TestStatusFullReplaceDropsOld, ref passed, ref failed);

            Run("ItemStatusEvent (upsert): 미언급 item 보존",
                TestUpsertPreservesUntouched, ref passed, ref failed);
            Run("ItemStatusEvent (upsert): amount=0 → 제거",
                TestUpsertRemovesWhenZero, ref passed, ref failed);
            Run("ItemStatusEvent (upsert): 신규 Id 추가",
                TestUpsertAddsNew, ref passed, ref failed);

            // NOTE: HandleItemStatus 는 outer list 만 복제 (`new List<Item>(data.Items)`) 하고
            // Item element 는 reference 공유. 따라서 packet 의 Item.Amount 를 외부에서 변경하면
            // store cache 도 같이 변함. 이는 의도된 contract 가 아닐 가능성이 있지만 (store 의
            // 주석은 defensive 의도를 시사) 현재 구현의 실제 동작. ItemDiff / ItemStatusEvent
            // 만 CloneItem 으로 진짜 deep copy 한다는 사실은 아래 1 case 로만 가드.
            Run("Defensive copy: ItemDiff 후 packet Item 변경 → store 영향 없음",
                TestDefensiveCopyDiff, ref passed, ref failed);

            Debug.Log($"=== ItemStore Business 테스트 완료: {passed} passed, {failed} failed ===");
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

        private static (NetworkEventBus bus, ItemStore store, StubLobbyClient lobby) NewStore()
        {
            var bus = new NetworkEventBus();
            var lobby = new StubLobbyClient();
            var store = new ItemStore(bus, lobby, new CmsProvider());
            return (bus, store, lobby);
        }

        private static Item MkItem(ulong id, int no, long amount, int lv = 1)
        {
            return new Item
            {
                Id = new ItemId(id),
                No = new ItemNo(no),
                Amount = new I64Id(amount),
                Lv = lv,
            };
        }

        private static long Amt(IReadOnlyList<Item> items, ulong id)
        {
            foreach (var it in items)
            {
                if ((ulong)it.Id == id)
                {
                    return (long)it.Amount;
                }
            }
            return -1; // not found
        }

        // --- GetItemAmount ---

        private static void TestGetItemAmountSumsAllStacks()
        {
            var (bus, store, _) = NewStore();
            bus.Publish(new ItemStatus
            {
                Items = new List<Item>
                {
                    MkItem(1, 100, 5),
                    MkItem(2, 100, 7),
                    MkItem(3, 200, 99),
                    MkItem(4, 100, 3),
                },
            });
            long sum = store.GetItemAmount(new ItemNo(100));
            if (sum != 15)
            {
                throw new Exception($"GetItemAmount(100) = {sum}, want 15");
            }
            store.Dispose();
        }

        private static void TestGetItemAmountNoMatch()
        {
            var (bus, store, _) = NewStore();
            bus.Publish(new ItemStatus
            {
                Items = new List<Item> { MkItem(1, 100, 5) },
            });
            if (store.GetItemAmount(new ItemNo(999)) != 0)
            {
                throw new Exception($"GetItemAmount(999) != 0");
            }
            store.Dispose();
        }

        // --- ItemDiff ---

        private static void TestDiffAddsNewWhenPositive()
        {
            var (bus, store, _) = NewStore();
            bus.Publish(new ItemDiffEvent(new List<Item> { MkItem(1, 100, 5) }));
            if (store.Items.Count != 1 || (long)store.Items[0].Amount != 5)
            {
                throw new Exception($"diff add new failed: count={store.Items.Count}");
            }
            store.Dispose();
        }

        private static void TestDiffSkipsNewWhenZeroOrNegative()
        {
            var (bus, store, _) = NewStore();
            bus.Publish(new ItemDiffEvent(new List<Item> { MkItem(1, 100, 0), MkItem(2, 100, -3) }));
            if (store.Items.Count != 0)
            {
                throw new Exception($"diff with zero/negative amount must skip new entries; count={store.Items.Count}");
            }
            store.Dispose();
        }

        private static void TestDiffAccumulatesExisting()
        {
            var (bus, store, _) = NewStore();
            // 사전 status
            bus.Publish(new ItemStatus
            {
                Items = new List<Item> { MkItem(1, 100, 10) },
            });
            // diff +5
            bus.Publish(new ItemDiffEvent(new List<Item> { MkItem(1, 100, 5) }));
            if (Amt(store.Items, 1) != 15)
            {
                throw new Exception($"existing accumulate: amount = {Amt(store.Items, 1)}, want 15");
            }
            store.Dispose();
        }

        private static void TestDiffRemovesWhenAccumulatesToZero()
        {
            var (bus, store, _) = NewStore();
            bus.Publish(new ItemStatus
            {
                Items = new List<Item> { MkItem(1, 100, 10) },
            });
            bus.Publish(new ItemDiffEvent(new List<Item> { MkItem(1, 100, -10) }));
            if (Amt(store.Items, 1) != -1)
            {
                throw new Exception($"id=1 should be removed when total reaches 0; remaining amount = {Amt(store.Items, 1)}");
            }
            store.Dispose();
        }

        private static void TestDiffRemovesWhenAccumulatesNegative()
        {
            // 서버 contract 위반 case — underflow. store 가 LogError 후 entry 제거.
            // expect: id 제거. 단, 로그 검증은 unity-cli 로 본 테스트에선 skip.
            var (bus, store, _) = NewStore();
            bus.Publish(new ItemStatus
            {
                Items = new List<Item> { MkItem(1, 100, 5) },
            });
            bus.Publish(new ItemDiffEvent(new List<Item> { MkItem(1, 100, -10) }));
            if (Amt(store.Items, 1) != -1)
            {
                throw new Exception($"id=1 should be removed on underflow; remaining = {Amt(store.Items, 1)}");
            }
            store.Dispose();
        }

        private static void TestDiffOverwritesLvOpt()
        {
            // diff 의 Lv/Opt 는 post-state 값. 무조건 overwrite — guard "non-default 면만"
            // 같은 로직이 끼면 server 의 명시적 clear 가 누락됨.
            var (bus, store, _) = NewStore();
            bus.Publish(new ItemStatus
            {
                Items = new List<Item> { MkItem(1, 100, 10, lv: 5) },
            });
            bus.Publish(new ItemDiffEvent(new List<Item>
            {
                new Item
                {
                    Id = new ItemId(1),
                    No = new ItemNo(100),
                    Amount = new I64Id(1), // +1 → total 11
                    Lv = 7, // 변경
                },
            }));
            if (store.Items.Count != 1 || store.Items[0].Lv != 7)
            {
                throw new Exception($"Lv not overwritten: {(store.Items.Count > 0 ? store.Items[0].Lv : -1)}, want 7");
            }
            store.Dispose();
        }

        // --- ItemStatus full ---

        private static void TestStatusFullReplaceDropsOld()
        {
            var (bus, store, _) = NewStore();
            bus.Publish(new ItemStatus
            {
                Items = new List<Item>
                {
                    MkItem(1, 100, 5),
                    MkItem(2, 200, 7),
                    MkItem(3, 300, 9),
                },
            });
            bus.Publish(new ItemStatus
            {
                Items = new List<Item> { MkItem(4, 400, 11) },
            });
            if (store.Items.Count != 1 || (ulong)store.Items[0].Id != 4)
            {
                throw new Exception($"full replace failed; count={store.Items.Count}");
            }
            store.Dispose();
        }

        // --- ItemStatusEvent (embedded upsert) ---

        private static void TestUpsertPreservesUntouched()
        {
            var (bus, store, _) = NewStore();
            bus.Publish(new ItemStatus
            {
                Items = new List<Item>
                {
                    MkItem(1, 100, 5),
                    MkItem(2, 200, 7),
                },
            });
            // upsert id=1 만 — id=2 는 그대로 유지되어야.
            bus.Publish(new ItemStatusEvent(new List<Item> { MkItem(1, 100, 99) }));
            if (Amt(store.Items, 1) != 99)
            {
                throw new Exception($"upsert id=1 failed; amount = {Amt(store.Items, 1)}");
            }
            if (Amt(store.Items, 2) != 7)
            {
                throw new Exception($"untouched id=2 lost; amount = {Amt(store.Items, 2)}");
            }
            store.Dispose();
        }

        private static void TestUpsertRemovesWhenZero()
        {
            var (bus, store, _) = NewStore();
            bus.Publish(new ItemStatus
            {
                Items = new List<Item> { MkItem(1, 100, 5) },
            });
            bus.Publish(new ItemStatusEvent(new List<Item> { MkItem(1, 100, 0) }));
            if (Amt(store.Items, 1) != -1)
            {
                throw new Exception($"upsert amount=0 should remove; still amount = {Amt(store.Items, 1)}");
            }
            store.Dispose();
        }

        private static void TestUpsertAddsNew()
        {
            var (bus, store, _) = NewStore();
            bus.Publish(new ItemStatus { Items = new List<Item>() });
            bus.Publish(new ItemStatusEvent(new List<Item> { MkItem(7, 100, 3) }));
            if (Amt(store.Items, 7) != 3)
            {
                throw new Exception($"upsert new failed; amount = {Amt(store.Items, 7)}");
            }
            store.Dispose();
        }

        // --- Defensive copy ---

        private static void TestDefensiveCopyDiff()
        {
            var (bus, store, _) = NewStore();
            var packetItem = MkItem(1, 100, 10);
            bus.Publish(new ItemDiffEvent(new List<Item> { packetItem }));
            packetItem.Amount = new I64Id(999);
            if ((long)store.Items[0].Amount != 10)
            {
                throw new Exception($"diff store cache mutated via packet item: amount = {(long)store.Items[0].Amount}, want 10");
            }
            store.Dispose();
        }

        // --- Stub ---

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
