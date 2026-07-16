#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend.Dto;
using FS1.Backend.Local;
using FS1.Backend.Local.World;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;
using UnityEditor;
using UnityEngine;
// `LocalBackend` is both a namespace (FS1.Backend.Local) and a type; alias the type (the
// RunLocalCheatTests idiom).
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;

namespace FS1.Editor.Diagnostics
{
    // Friend dev-bot tests — verifies the DEV-ONLY procedural passive-bot scaffold + the bot-backed
    // LocalFriendBackend graph (Phase 1.3). Editor-only, so it always sees the dev (bots-compiled-in)
    // build; a Steam RELEASE build (where the bots compile out) never compiles Editor scripts.
    //
    // Coverage:
    //   (a) ListAsync returns the generated bot friends AND publishes a FriendList (FriendStore bridge).
    //   (b) AddRequest on a recommend candidate makes that bot a friend (instant acceptance).
    //   (c) VisitAsync returns a bot's procedural homestead (non-empty facilities).
    //   (d) HelpFacilityAsync grants the PLAYER +FriendHelpHeartPerHelp hearts against the shared
    //       LocalItemModel (assert the ItemDiff + the model heart amount rose) and raises the bot's
    //       intimacy by FriendIntimacyPerHelp.
    //   (e) A guestbook write on a bot's book then a list returns the entry (the stateful path over a
    //       bot owner_user_id).
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalFriendBot Tests".
    public static class RunLocalFriendBotTests
    {
        // Distinct from every other runner's TestSteamId so runners never share a DB file.
        private const ulong TestSteamId = 6789012345678923UL;
        private const string ResultKey = "FS1.Test.RunLocalFriendBotTests.Result";

        [MenuItem("FS1/Test/Run LocalFriendBot Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalFriendBot 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            CmsManager.Initialize();

            PlayerPrefs.DeleteKey(ResultKey);
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("(a) ListAsync → 생성된 봇 친구 반환 + FriendList publish",
                TestListReturnsBots, v => passed += v, e => failed += e);
            await Run("(b) AddRequest → 추천 봇이 친구가 됨",
                TestAddRequestBecomesFriend, v => passed += v, e => failed += e);
            await Run("(c) VisitAsync → 봇 홈스테드 시설 반환(비어있지 않음)",
                TestVisitReturnsHomestead, v => passed += v, e => failed += e);

            // (d) needs the ItemNoHeart CMS row to exist (else GrantAttachments grants nothing). The
            // heart item_no is present in the go server CMS but not yet in the client Item CSV — a
            // user-managed CMS data gap, not a code defect. Skip (d) loudly when the row is absent so
            // the in-memory scaffold (a/b/c/e) still validates; once the CSV carries item_no
            // ItemNoHeart the help grant is exercised end-to-end.
            if (CmsManager.GetItem((int)ItemNoHeart.Value) != null)
            {
                await Run("(d) HelpFacilityAsync → +하트 지급(모델/ItemDiff) + 친밀도 상승",
                    TestHelpGrantsHeartAndIntimacy, v => passed += v, e => failed += e);
            }
            else
            {
                Debug.LogWarning($"  (d) SKIPPED: CMS has no ItemNoHeart (item_no {(int)ItemNoHeart.Value}) " +
                    "— add the heart row to the client Item CSV to exercise the help grant end-to-end");
            }

            await Run("(e) 봇 방명록 write → list 에 반영",
                TestGuestbookWriteThenList, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== LocalFriendBot 테스트 완료: {passed} passed, {failed} failed ===";
            Debug.Log(summary);
            PlayerPrefs.SetString(ResultKey, $"{passed} passed, {failed} failed");
            PlayerPrefs.Save();
        }

        private static async UniTask Run(string name, Func<UniTask> body,
            Action<int> onPass, Action<int> onFail)
        {
            try
            {
                await body();
                onPass(1);
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                onFail(1);
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }

        // --- Test bodies ---

        private static async UniTask TestListReturnsBots()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalFriendBackend friend,
                LocalItemModel itemModel, long userId) = await NewFriendBackend();

            FriendList published = null;
            Action<FriendList> handler = fl => published = fl;
            bus.Subscribe(handler);
            NetworkResponse<FriendList> res;
            try
            {
                res = await friend.ListAsync();
            }
            finally
            {
                bus.Unsubscribe(handler);
            }

            if (!res.IsSuccess)
            {
                throw new Exception("ListAsync should succeed");
            }
            if (res.Data.Friends == null || res.Data.Friends.Count == 0)
            {
                throw new Exception("ListAsync returned no bot friends");
            }
            if (published == null)
            {
                throw new Exception("ListAsync did not publish a FriendList (the FriendStore bridge)");
            }
            if (published.Friends.Count != res.Data.Friends.Count)
            {
                throw new Exception(
                    $"published FriendList count={published.Friends.Count}, response count={res.Data.Friends.Count}");
            }
        }

        private static async UniTask TestAddRequestBecomesFriend()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalFriendBackend friend,
                LocalItemModel itemModel, long userId) = await NewFriendBackend();

            NetworkResponse<FriendRecommend> rec = await friend.RecommendAsync();
            if (!rec.IsSuccess || rec.Data.Friends == null || rec.Data.Friends.Count == 0)
            {
                throw new Exception("RecommendAsync returned no candidate bots");
            }
            UserId candidate = rec.Data.Friends[0].UserId;

            NetworkResponse<FriendAddRequest> add = await friend.AddRequestAsync(candidate);
            if (!add.IsSuccess)
            {
                throw new Exception("AddRequestAsync should succeed");
            }

            NetworkResponse<FriendList> list = await friend.ListAsync();
            bool nowFriend = false;
            foreach (FriendSummary f in list.Data.Friends)
            {
                if (f.UserId.Value == candidate.Value)
                {
                    nowFriend = true;
                    break;
                }
            }
            if (!nowFriend)
            {
                throw new Exception("candidate bot did not become a friend after AddRequest");
            }
        }

        private static async UniTask TestVisitReturnsHomestead()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalFriendBackend friend,
                LocalItemModel itemModel, long userId) = await NewFriendBackend();

            UserId friendBot = await FirstFriendBotAsync(friend);
            NetworkResponse<FriendVisit> visit = await friend.VisitAsync(friendBot);
            if (!visit.IsSuccess)
            {
                throw new Exception("VisitAsync should succeed for a friend bot");
            }
            if (visit.Data.Facilities == null || visit.Data.Facilities.Count == 0)
            {
                throw new Exception("VisitAsync returned an empty homestead");
            }
        }

        private static async UniTask TestHelpGrantsHeartAndIntimacy()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalFriendBackend friend,
                LocalItemModel itemModel, long userId) = await NewFriendBackend();

            UserId friendBot = await FirstFriendBotAsync(friend);

            // A producing facility from the bot's homestead (the help target).
            NetworkResponse<FriendVisit> visit = await friend.VisitAsync(friendBot);
            FacilityId producing = default;
            bool found = false;
            foreach (Facility f in visit.Data.Facilities)
            {
                if (f.ProductionNo.Value != 0 && f.ProducingStartUnixSec.Value != 0 &&
                    f.AssignedCrewNo.Value != 0)
                {
                    producing = f.Id;
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                throw new Exception("bot homestead has no producing facility to help");
            }

            int heartNo = (int)ItemNoHeart.Value;
            long beforeModel = ModelAmount(itemModel, heartNo);

            NetworkResponse<FriendHelpFacility> help = await friend.HelpFacilityAsync(friendBot, producing);
            if (!help.IsSuccess)
            {
                throw new Exception("HelpFacilityAsync should succeed for a producing friend-bot facility");
            }

            // The response ItemDiff carries the heart delta (+FriendHelpHeartPerHelp).
            long diffHeart = 0;
            if (help.Data.ItemDiff != null)
            {
                foreach (Item it in help.Data.ItemDiff)
                {
                    if ((int)it.No == heartNo)
                    {
                        diffHeart += (long)it.Amount;
                    }
                }
            }
            if (diffHeart != FriendHelpHeartPerHelp.Value)
            {
                throw new Exception(
                    $"help ItemDiff heart delta={diffHeart}, want {FriendHelpHeartPerHelp.Value}");
            }

            // The shared LocalItemModel heart amount rose by the same amount (the real player-side grant).
            long afterModel = ModelAmount(itemModel, heartNo);
            if (afterModel != beforeModel + FriendHelpHeartPerHelp.Value)
            {
                throw new Exception(
                    $"model heart amount={afterModel}, want before({beforeModel})+{FriendHelpHeartPerHelp.Value}");
            }

            // The bot's intimacy rose by FriendIntimacyPerHelp (was 0 on a fresh roster).
            if (help.Data.Friend == null || help.Data.Friend.Intimacy != FriendIntimacyPerHelp.Value)
            {
                throw new Exception(
                    $"bot intimacy={help.Data.Friend?.Intimacy}, want {FriendIntimacyPerHelp.Value}");
            }

            // No boost for passive bots.
            if (help.Data.HelpBoostExpireUnixSec.Value != 0)
            {
                throw new Exception(
                    $"HelpBoostExpireUnixSec={help.Data.HelpBoostExpireUnixSec.Value}, want 0 (bots carry no boost)");
            }
        }

        private static async UniTask TestGuestbookWriteThenList()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalFriendBackend friend,
                LocalItemModel itemModel, long userId) = await NewFriendBackend();

            UserId friendBot = await FirstFriendBotAsync(friend);
            const string text = "hello bot";

            NetworkResponse<GuestbookWrite> write = await friend.WriteGuestbookAsync(friendBot, text);
            if (!write.IsSuccess)
            {
                throw new Exception("WriteGuestbookAsync should succeed on a bot's book");
            }

            NetworkResponse<GuestbookList> list = await friend.ListGuestbookAsync(friendBot);
            if (!list.IsSuccess || list.Data.Entries == null)
            {
                throw new Exception("ListGuestbookAsync should succeed");
            }
            bool found = false;
            foreach (GuestbookEntry e in list.Data.Entries)
            {
                if (e.Text == text)
                {
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                throw new Exception("guestbook list did not return the written entry");
            }
        }

        // --- Helpers ---

        // The first bot currently marked a friend (the roster seeds several friends by default).
        private static async UniTask<UserId> FirstFriendBotAsync(LocalFriendBackend friend)
        {
            NetworkResponse<FriendList> list = await friend.ListAsync();
            if (list.Data.Friends == null || list.Data.Friends.Count == 0)
            {
                throw new Exception("no friend bots in the roster");
            }
            return list.Data.Friends[0].UserId;
        }

        // The shared items model's current deobfuscated amount for an item_no.
        private static long ModelAmount(LocalItemModel model, int itemNo)
        {
            foreach (Item item in model.ToStatusDtos())
            {
                if ((int)item.No == itemNo)
                {
                    return (long)item.Amount;
                }
            }
            return 0;
        }

        // Builds a fresh real LocalBackend with a New-Game save, the shared LocalItemModel loaded +
        // stamped, and a LocalFriendBackend wired to the item plumbing the dev heart grant needs
        // (mirrors the RunLocalCheatTests harness, trimmed to the friend backend's deps).
        private static async UniTask<(LocalBackendImpl, NetworkEventBus, LocalFriendBackend,
            LocalItemModel, long)> NewFriendBackend()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new CmsProvider(), NewSaveDb(backend));

            NewSaveResult result = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }
            long userId = result.SaveId.Value.Value;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            var bus = new NetworkEventBus();
            var cms = new CmsProvider();
            var itemModel = new LocalItemModel();
            var itemDb = new LocalItemDatabase(backend);

            // Load + STAMP the shared items model (the heart grant validates its freshness against the
            // active save, exactly like the production LocalItemBackend load).
            List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
            itemModel.LoadFrom(itemRows, backend.ActiveSaveId.GetValueOrDefault());

            // A minimal track backend (the GetItem accumulation entry point). Its model is left
            // UNLOADED — accumulation then silently skips (the heart grant still lands), which is all
            // these tests need (they do not assert the TrackDiff).
            var facilityModel = new LocalFacilityModel();
            var trackModel = new LocalTrackModel();
            var trackDb = new LocalTrackDatabase(backend, itemDb);
            var track = new LocalTrackBackend(
                backend, bus, trackDb, cms,
                trackModel, itemModel, facilityModel, new LocalItemWorld(itemModel, cms),
                new LocalTrackWorld(backend, trackDb, cms, trackModel, itemModel, facilityModel,
                    new LocalFleetModel(), new LocalCrewModel(), new LocalUserModel()));

            var friend = new LocalFriendBackend(
                backend, new LocalFriendDatabase(backend), bus,
                cms, itemModel, itemDb, new LocalItemWorld(itemModel, cms), track);
            return (backend, bus, friend, itemModel, userId);
        }

        // Constructs a real LocalSaveDatabase over the test LocalBackend (copied verbatim from the
        // RunLocalCheatTests harness — the same nested graph VContainer builds in production).
        private static LocalSaveDatabase NewSaveDb(LocalBackendImpl backend)
        {
            var crewDb = new LocalCrewDatabase(backend);
            return new LocalSaveDatabase(
                backend,
                new LocalItemDatabase(backend),
                new LocalFacilityDatabase(backend, new LocalItemDatabase(backend), crewDb),
                new LocalFleetDatabase(backend),
                new LocalMailDatabase(backend, new LocalItemDatabase(backend)));
        }
    }
}
#endif
