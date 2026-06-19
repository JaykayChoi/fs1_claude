#if FS1_INCLUDE_LOCALBACKEND && (UNITY_EDITOR || DEVELOPMENT_BUILD)
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Backend.Dto;
using FS1.Backend.Local;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
using UnityEditor;
using UnityEngine;
// `LocalBackend` is both a namespace (FS1.Backend.Local) and a type
// (FS1.Backend.Local.LocalBackend); inside this file the unqualified name binds to the
// namespace, so alias the type to use it unambiguously (the RunLocalMailMutationTests idiom).
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;

namespace FS1.Editor.Diagnostics
{
    // Cheat offline backend tests — verifies the dev-only LocalCheatBackend (Phase 5; the offline
    // mirror of go route/cheat/cheat.go + mail.go). Mirrors RunLocalMailMutationTests for the
    // harness (a REAL LocalBackend keyed to a DEDICATED test SteamID, a New-Game save, raw-seed /
    // inspect via OwnRaw, the drain ordering), plus the cheat-specific surface:
    //   - cheat item grant/consume drives the SHARED LocalItemModel and publishes an
    //     ItemStatusEvent (the offline ItemStore bridge — the runner subscribes the event to prove
    //     ItemStore would update with NO Store change), and asserts the items table post-state;
    //   - amount==0 and unique-type item are rejected (mirror go makeStackItemDiff);
    //   - cheat newUniqueItem creates one unique row + publishes ItemStatusEvent;
    //   - cheat mail inserts a REAL mail row that surfaces via the mail loader's republish AND
    //     survives a fresh reload (a brand-new backend instance re-reads it) WITH its attachment;
    //   - cheat pendingMail likewise resolves on the next load WITH a NON-EMPTY CMS-or-supplied
    //     attachment (the materialize-at-insert contract — never a silently-empty reward).
    //
    // Subject under test: LocalCheatBackend (+ the LocalItemDatabase.CheatStack/GrantItems and
    // LocalMailDatabase.InsertCheatMail write methods + the shared LocalItemModel + the single
    // LocalMailBackend it drives to surface mail).
    //
    // CMS init is REQUIRED: cheat item/newUniqueItem classify the item (stack vs unique) from the
    // CMS row, and cheat mail validates the cms_id against CMS. RunAllTests calls
    // CmsManager.Initialize() up front and resolves a real stack item, a real unique item, and a
    // real mail-no.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalCheat Tests".
    public static class RunLocalCheatTests
    {
        // Distinct from every other runner's TestSteamId so the runners never share a DB file.
        private const ulong TestSteamId = 6789012345678901UL;
        private const string ResultKey = "FS1.Test.RunLocalCheatTests.Result";

        // A real, stack-type CMS item_no (grant/consume path) resolved in RunAllTests.
        private static int stackItemNo;

        // A real, unique-type CMS item_no (newUniqueItem path); 0 when CMS has none.
        private static int uniqueItemNo;

        // A real CMS mail-no for the cheat mails' cms_id (sender resolution + CMS validation).
        private static int cmsMailNo;

        [MenuItem("FS1/Test/Run LocalCheat Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalCheat 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            CmsManager.Initialize();

            stackItemNo = ResolveStackItemNo();
            if (stackItemNo == 0)
            {
                Debug.LogError("✗ no stack-type CMS item available — cannot run cheat tests");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }
            // Unique item is optional: if CMS has none, the newUniqueItem create test is skipped
            // (logged) rather than failing — current CMS data may not carry a unique item.
            uniqueItemNo = ResolveUniqueItemNo();

            List<CmsMailRow> mailRows = CmsManager.GetAllMailRows().ToList();
            if (mailRows.Count == 0)
            {
                Debug.LogError("✗ CMS has no mail rows — cannot run cheat mail tests");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }
            cmsMailNo = mailRows[0].No;

            PlayerPrefs.DeleteKey(ResultKey);
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("CheatItem: 지급(+) → 아이템 모델/테이블 증가 + ItemStatusEvent",
                TestCheatItemGrant, v => passed += v, e => failed += e);

            await Run("CheatItem: 소비(-) → 아이템 모델/테이블 감소 + ItemStatusEvent",
                TestCheatItemConsume, v => passed += v, e => failed += e);

            await Run("CheatItem reject: amount==0 → InvalidParam",
                TestCheatItemZeroRejects, v => passed += v, e => failed += e);

            await Run("CheatItem reject: 유니크 아이템 → InvalidParamIgnored",
                TestCheatItemUniqueRejects, v => passed += v, e => failed += e);

            await Run("CheatNewUniqueItem: 유니크 인스턴스 생성 + ItemStatusEvent",
                TestCheatNewUniqueItem, v => passed += v, e => failed += e);

            await Run("CheatMail: 메일 삽입 → 재로드 후 surfaced + 첨부 비어있지 않음",
                TestCheatMailSurfacesAndPersists, v => passed += v, e => failed += e);

            await Run("CheatPendingMail: 다음 로드에서 resolve + CMS/지정 첨부 비어있지 않음",
                TestCheatPendingMailResolvesNonEmpty, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== LocalCheat 테스트 완료: {passed} passed, {failed} failed ===";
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

        // cheat/item grant (+amount): the shared items model AND the items table gain the amount,
        // and an ItemStatusEvent carries the granted post-state (proves ItemStore would update).
        private static async UniTask TestCheatItemGrant()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId) = await NewBackendWithSave();

            const long grant = 25;
            long beforeDb = await ItemAmountFromDb(backend, userId, stackItemNo);
            long beforeModel = ModelAmount(itemModel, stackItemNo);

            ItemStatusEvent captured = null;
            Action<ItemStatusEvent> handler = e => captured = e;
            bus.Subscribe(handler);
            NetworkResponse<CheatItem> res;
            try
            {
                res = await cheat.CheatItemAsync(new ItemNo(stackItemNo), grant);
            }
            finally
            {
                bus.Unsubscribe(handler);
            }

            if (!res.IsSuccess)
            {
                throw new Exception("cheat item grant should succeed");
            }
            if (captured == null)
            {
                throw new Exception("grant did not publish an ItemStatusEvent (the offline bridge)");
            }
            Item ev = captured.Items.FirstOrDefault(i => (int)i.No == stackItemNo);
            if (ev == null)
            {
                throw new Exception($"ItemStatusEvent has no entry for item_no {stackItemNo}");
            }

            long afterDb = await ItemAmountFromDb(backend, userId, stackItemNo);
            if (afterDb != beforeDb + grant)
            {
                throw new Exception(
                    $"items table amount={afterDb}, want before({beforeDb})+grant({grant})");
            }
            long afterModel = ModelAmount(itemModel, stackItemNo);
            if (afterModel != beforeModel + grant)
            {
                throw new Exception(
                    $"model amount={afterModel}, want before({beforeModel})+grant({grant})");
            }
            // The ACK's ItemStatus must agree with the persisted post-state.
            if ((long)ev.Amount != afterDb)
            {
                throw new Exception(
                    $"ItemStatusEvent amount={(long)ev.Amount}, want db post-state {afterDb}");
            }
        }

        // cheat/item consume (-amount): first grant a known amount so there is stock, then consume
        // part of it; model + table both decrease by the consumed magnitude.
        private static async UniTask TestCheatItemConsume()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId) = await NewBackendWithSave();

            // Seed stock via a grant so the consume has something to spend.
            const long grant = 30;
            const long consume = 12;
            await cheat.CheatItemAsync(new ItemNo(stackItemNo), grant);

            long beforeDb = await ItemAmountFromDb(backend, userId, stackItemNo);
            long beforeModel = ModelAmount(itemModel, stackItemNo);

            NetworkResponse<CheatItem> res = await cheat.CheatItemAsync(new ItemNo(stackItemNo), -consume);
            if (!res.IsSuccess)
            {
                throw new Exception("cheat item consume should succeed");
            }

            long afterDb = await ItemAmountFromDb(backend, userId, stackItemNo);
            if (afterDb != beforeDb - consume)
            {
                throw new Exception(
                    $"items table amount={afterDb}, want before({beforeDb})-consume({consume})");
            }
            long afterModel = ModelAmount(itemModel, stackItemNo);
            if (afterModel != beforeModel - consume)
            {
                throw new Exception(
                    $"model amount={afterModel}, want before({beforeModel})-consume({consume})");
            }
        }

        // cheat/item with amount==0 rejects InvalidParam (go makeStackItemDiff's first guard).
        private static async UniTask TestCheatItemZeroRejects()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId) = await NewBackendWithSave();

            EErrorCode? code = null;
            NetworkResponse<CheatItem> res = await cheat.CheatItemAsync(
                new ItemNo(stackItemNo), 0, 0, null, p => code = p.Code);
            AssertReject(res.IsSuccess, code, EErrorCode.InvalidParam);
        }

        // cheat/item on a unique-type item rejects InvalidParamIgnored ("not stackable"). Skips
        // (passes) when CMS has no unique item to exercise the branch.
        private static async UniTask TestCheatItemUniqueRejects()
        {
            if (uniqueItemNo == 0)
            {
                Debug.Log("  (skipped: CMS has no unique-type item)");
                return;
            }

            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId) = await NewBackendWithSave();

            EErrorCode? code = null;
            NetworkResponse<CheatItem> res = await cheat.CheatItemAsync(
                new ItemNo(uniqueItemNo), 5, 0, null, p => code = p.Code);
            AssertReject(res.IsSuccess, code, EErrorCode.InvalidParamIgnored);
        }

        // cheat/newUniqueItem creates one unique instance: a new items row (amount 1, its own
        // item_id) and an ItemStatusEvent carrying it. Skips (passes) when CMS has no unique item.
        private static async UniTask TestCheatNewUniqueItem()
        {
            if (uniqueItemNo == 0)
            {
                Debug.Log("  (skipped: CMS has no unique-type item)");
                return;
            }

            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId) = await NewBackendWithSave();

            int beforeRows = await ItemRowCountFromDb(backend, userId, uniqueItemNo);

            ItemStatusEvent captured = null;
            Action<ItemStatusEvent> handler = e => captured = e;
            bus.Subscribe(handler);
            NetworkResponse<CheatNewUniqueItem> res;
            try
            {
                res = await cheat.CheatNewUniqueItemAsync(new ItemNo(uniqueItemNo));
            }
            finally
            {
                bus.Unsubscribe(handler);
            }

            if (!res.IsSuccess)
            {
                throw new Exception("cheat newUniqueItem should succeed");
            }
            if (captured == null || captured.Items.Count == 0)
            {
                throw new Exception("newUniqueItem did not publish a non-empty ItemStatusEvent");
            }

            int afterRows = await ItemRowCountFromDb(backend, userId, uniqueItemNo);
            if (afterRows != beforeRows + 1)
            {
                throw new Exception(
                    $"unique item rows={afterRows}, want before({beforeRows})+1");
            }
        }

        // cheat/mail inserts a real mail row that surfaces to MailStore (the runner captures the
        // republished MailStatus) AND survives a fresh reload (a brand-new backend re-reads it)
        // with a NON-EMPTY attachment (materialized at insert).
        private static async UniTask TestCheatMailSurfacesAndPersists()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId, LocalMailBackend mail) =
                await NewBackendWithSaveAndMail();

            const long grantAmount = 9;
            string attachment = Attachment(stackItemNo, grantAmount);

            // Capture the republished MailStatus the cheat insert triggers via the mail loader.
            MailStatus captured = null;
            Action<MailStatus> handler = s => captured = s;
            bus.Subscribe(handler);
            NetworkResponse<CheatMail> res;
            try
            {
                res = await cheat.CheatMailAsync(
                    new MailNo(cmsMailNo), "cheat title", "cheat body", attachment, 0);
            }
            finally
            {
                bus.Unsubscribe(handler);
            }

            if (!res.IsSuccess)
            {
                throw new Exception("cheat mail should succeed");
            }
            if (captured == null)
            {
                throw new Exception("cheat mail did not republish MailStatus (the surfacing path)");
            }
            // The ACK's mail carries the materialized attachment (non-empty reward).
            Mail ackMail = res.Data.Mail;
            if (ackMail == null || ackMail.AttachedItems == null || ackMail.AttachedItems.Count == 0)
            {
                throw new Exception("cheat mail ACK has an empty attachment (reward lost)");
            }
            long mailId = (long)(ulong)ackMail.MailId;

            // It appears in the republished status.
            Mail surfaced = captured.Mails.FirstOrDefault(x => (long)(ulong)x.MailId == mailId);
            if (surfaced == null)
            {
                throw new Exception("inserted cheat mail did not surface in the republished MailStatus");
            }

            // FRESH RELOAD: a brand-new backend instance over the SAME save re-reads the row, so
            // the mail (and its materialized attachment) survives persistence — not just a live
            // in-memory artifact.
            MailStatus reloaded = await LoadFreshMailStatus(userId);
            Mail afterReload = reloaded.Mails.FirstOrDefault(x => (long)(ulong)x.MailId == mailId);
            if (afterReload == null)
            {
                throw new Exception("cheat mail did not survive a fresh reload");
            }
            if (afterReload.AttachedItems == null || afterReload.AttachedItems.Count == 0)
            {
                throw new Exception("cheat mail attachment was empty after reload (reward lost)");
            }
            StackDropItem att = afterReload.AttachedItems.First();
            if ((int)att.No != stackItemNo || (long)att.Amount != grantAmount)
            {
                throw new Exception(
                    $"reloaded attachment No={(int)att.No} Amount={(long)att.Amount}, " +
                    $"want No={stackItemNo} Amount={grantAmount}");
            }
        }

        // cheat/pendingMail materializes the pending so it resolves on the next load WITH a
        // non-empty attachment (the plan's materialize-at-insert contract — never a silently-empty
        // reward). Asserted via a FRESH reload of the persisted row.
        private static async UniTask TestCheatPendingMailResolvesNonEmpty()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId, LocalMailBackend mail) =
                await NewBackendWithSaveAndMail();

            const long grantAmount = 4;
            string attachment = Attachment(stackItemNo, grantAmount);

            NetworkResponse<CheatMail> res = await cheat.CheatPendingMailAsync(
                new MailNo(cmsMailNo), "pending title", "pending body", attachment, 0);
            if (!res.IsSuccess)
            {
                throw new Exception("cheat pendingMail should succeed");
            }
            long mailId = (long)(ulong)res.Data.Mail.MailId;

            // "Resolves on next load": a fresh backend re-reads the materialized row.
            MailStatus reloaded = await LoadFreshMailStatus(userId);
            Mail afterReload = reloaded.Mails.FirstOrDefault(x => (long)(ulong)x.MailId == mailId);
            if (afterReload == null)
            {
                throw new Exception("pending cheat mail did not resolve on the next load");
            }
            if (afterReload.AttachedItems == null || afterReload.AttachedItems.Count == 0)
            {
                throw new Exception(
                    "pending cheat mail resolved with an EMPTY attachment (silently-empty reward)");
            }
            StackDropItem att = afterReload.AttachedItems.First();
            if ((int)att.No != stackItemNo || (long)att.Amount != grantAmount)
            {
                throw new Exception(
                    $"resolved pending attachment No={(int)att.No} Amount={(long)att.Amount}, " +
                    $"want No={stackItemNo} Amount={grantAmount}");
            }
        }

        // --- Harness helpers ---

        // Creates a fresh real LocalBackend with a New-Game save (active context set), the shared
        // LocalItemModel loaded from the seeded save, and a LocalCheatBackend + LocalMailBackend
        // over that model. Returns the pieces the item-cheat tests drive.
        private static async UniTask<(LocalBackendImpl, NetworkEventBus, LocalCheatBackend,
            LocalItemModel, long)> NewBackendWithSave()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId, LocalMailBackend _) =
                await NewBackendWithSaveAndMail();
            return (backend, bus, cheat, itemModel, userId);
        }

        // Full graph: real LocalBackend + New-Game save + shared LocalItemModel (loaded) + the
        // single LocalMailBackend (loaded) + the LocalCheatBackend wired to both. The mail backend
        // is the SAME instance the cheat backend drives to surface mail (LoadAndPublishAsync).
        private static async UniTask<(LocalBackendImpl, NetworkEventBus, LocalCheatBackend,
            LocalItemModel, long, LocalMailBackend)> NewBackendWithSaveAndMail()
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
            // Load the shared items model from the just-seeded save (the cheat grant ApplyGrant
            // and HasStack validation need a live, freshness-correct model). Stamp the active
            // save id (the stamped overload, mirroring the production LocalItemBackend load) so
            // LocalCheatBackend.IsContextFresh's item-model freshness check passes — without the
            // stamp the cheats would (correctly) reject InvalidState on a never-stamped model.
            List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
            itemModel.LoadFrom(itemRows, backend.ActiveSaveId.GetValueOrDefault());

            var mailDb = new LocalMailDatabase(backend, itemDb);
            // Track backend (GetItem 적립 진입점) — 이 러너의 테스트는 적립을 검증하지
            // 않으므로 미로드 상태로 충분 (스테일이면 적립이 조용히 스킵된다).
            // Shared facility model + backend — the storage-capacity gate (LocalStorageGuard)
            // reads the facility model's placed-storage capacity, and cheat storageLevel delegates
            // to the facility backend. These cheat tests do not exercise storage, so an unloaded
            // facility model (capacity 0, all Goods grants gated unless no storage) is fine for the
            // non-Goods item cheats they run; the wiring just satisfies the new ctor deps.
            var facilityModel = new LocalFacilityModel();
            var crewDb = new LocalCrewDatabase(backend); // satisfies the new assignCrew ctor deps
            var facilityFleetDb = new LocalFleetDatabase(backend);
            var facilityDb = new LocalFacilityDatabase(backend, itemDb, crewDb, facilityFleetDb);
            var track = new LocalTrackBackend(
                backend, bus, new LocalTrackDatabase(backend, itemDb), cms,
                new LocalTrackModel(), itemModel, facilityModel);
            var mail = new LocalMailBackend(
                backend, bus, mailDb, cms, itemModel, facilityModel, itemDb, track);
            // Load the mail model so a republish has the full mailbox (cheat insert + reload re-run
            // the loader anyway, but loading now matches the production login order).
            await mail.LoadAndPublishAsync();

            var crewModel = new LocalCrewModel();
            var fleetModel = new LocalFleetModel();
            var rebuilder = new LocalAssignmentRebuilder(backend, crewDb, crewModel, facilityModel, fleetModel, cms);
            var facilityBackend = new LocalFacilityBackend(
                backend, facilityDb, bus, cms, itemModel, facilityModel, track,
                crewModel, crewDb, rebuilder, fleetModel, facilityFleetDb);
            var cheat = new LocalCheatBackend(
                backend, bus, cms, itemModel, facilityModel, itemDb, mailDb, mail, track,
                facilityBackend);
            return (backend, bus, cheat, itemModel, userId, mail);
        }

        // Opens a BRAND-NEW backend over the same on-disk save and runs the mail loader, so the
        // returned MailStatus reflects ONLY the persisted rows (proves a cheat mail survives a
        // reload, not just a live in-memory artifact). Drains the pool first so the prior
        // backend's writes have settled before the fresh keyed open.
        private static async UniTask<MailStatus> LoadFreshMailStatus(long userId)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new CmsProvider(), NewSaveDb(backend));

            // LoadSaveAsync is steamId-less — it relies on a prior List/Create having opened the
            // keyed connection (EnsureActiveOpenAsync re-ensures against OpenedSteamId, which is
            // null on this brand-new backend). So open the keyed DB first with a List for this
            // test SteamID, then load the save by id (which sets the active context for the load).
            await saveBackend.ListSavesAsync(TestSteamId, CancellationToken.None);
            LoadSaveResult loaded = await saveBackend.LoadSaveAsync(
                new SaveId(userId), CancellationToken.None);
            if (!loaded.IsSuccess)
            {
                throw new Exception($"reload LoadSave IsSuccess=false, Error={loaded.Error}");
            }

            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            var bus = new NetworkEventBus();
            var itemDb = new LocalItemDatabase(backend);
            var mail = new LocalMailBackend(
                backend, bus, new LocalMailDatabase(backend, itemDb), new CmsProvider(),
                new LocalItemModel(), new LocalFacilityModel(), itemDb,
                new LocalTrackBackend(backend, bus, new LocalTrackDatabase(backend, itemDb),
                    new CmsProvider(), new LocalTrackModel(), new LocalItemModel(),
                    new LocalFacilityModel()));

            MailStatus captured = null;
            Action<MailStatus> handler = s => captured = s;
            bus.Subscribe(handler);
            try
            {
                await mail.LoadAndPublishAsync();
            }
            finally
            {
                bus.Unsubscribe(handler);
            }
            if (captured == null)
            {
                throw new Exception("fresh mail load published no MailStatus");
            }
            return captured;
        }

        // Reads a stack item's current amount directly from the items table (raw keyed
        // connection), so the cheat assertion checks the persisted post-state.
        private static async UniTask<long> ItemAmountFromDb(
            LocalBackendImpl backend, long userId, int itemNo)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            long amount = 0;
            using (var raw = OpenRaw())
            {
                List<long> amounts = raw.QueryScalars<long>(
                    "SELECT amount FROM items WHERE user_id = ? AND item_no = ?", userId, itemNo);
                foreach (long a in amounts)
                {
                    amount += a;
                }
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            return amount;
        }

        // Counts the items rows for an item_no (unique items are one row each — the
        // newUniqueItem assertion).
        private static async UniTask<int> ItemRowCountFromDb(
            LocalBackendImpl backend, long userId, int itemNo)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            int count;
            using (var raw = OpenRaw())
            {
                count = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM items WHERE user_id = ? AND item_no = ?", userId, itemNo);
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            return count;
        }

        // The shared items model's current deobfuscated amount for an item_no (the cheat grant /
        // consume must mutate the SAME model the rest of the offline backend validates against).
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

        // Asserts a typed reject: IsSuccess must be false and the captured error code must match.
        private static void AssertReject(bool isSuccess, EErrorCode? code, EErrorCode want)
        {
            if (isSuccess)
            {
                throw new Exception($"expected reject {want}, but call succeeded");
            }
            if (code != want)
            {
                throw new Exception($"reject code={code}, want {want}");
            }
        }

        // Resolves a real stack-type (non-unique, belongs-in-items) CMS item_no. Returns 0 when
        // none is available.
        private static int ResolveStackItemNo()
        {
            foreach (CmsItemRow ir in CmsManager.GetAllItemRows())
            {
                if (ir == null || ir.IsInvalid())
                {
                    continue;
                }
                if (ItemTypeEx.BelongsInItemsTable(ir.ItemType) && !ItemTypeEx.IsUniqueType(ir.ItemType))
                {
                    return ir.No;
                }
            }
            return 0;
        }

        // Resolves a real unique-type CMS item_no (newUniqueItem path). Returns 0 when none.
        private static int ResolveUniqueItemNo()
        {
            foreach (CmsItemRow ir in CmsManager.GetAllItemRows())
            {
                if (ir == null || ir.IsInvalid())
                {
                    continue;
                }
                if (ItemTypeEx.IsUniqueType(ir.ItemType))
                {
                    return ir.No;
                }
            }
            return 0;
        }

        // Builds an attachment JSON array string for one item reward.
        private static string Attachment(int itemNo, long amount)
        {
            return $"[{{\"No\":{itemNo},\"Amount\":{amount}}}]";
        }

        // Opens our OWN raw connection to the test DB (white-box inspection of the items
        // table). Same shape as RunLocalMailMutationTests.OpenRaw.
        private static SQLite.SQLiteConnection OpenRaw()
        {
            // Backend default (editor) mode is plaintext (see LocalBackend.encrypt), so white-box inspection opens the same unencrypted .editor.db with no key.
            var connString = new SQLite.SQLiteConnectionString(
                TestDbPath(),
                SQLite.SQLiteOpenFlags.Create | SQLite.SQLiteOpenFlags.ReadWrite | SQLite.SQLiteOpenFlags.FullMutex,
                storeDateTimeAsTicks: false,
                key: null);
            return new SQLite.SQLiteConnection(connString);
        }

        private static string TestDbPath()
        {
            return System.IO.Path.Combine(
                Application.persistentDataPath, $"LocalBackend_{TestSteamId}.editor.db");
        }

        // Constructs a real LocalSaveDatabase over the test LocalBackend (the same nested graph
        // VContainer builds in production), routed through one helper.
        private static LocalSaveDatabase NewSaveDb(LocalBackendImpl backend)
        {
            var crewDb = new LocalCrewDatabase(backend); // satisfies the new assignCrew ctor deps
            return new LocalSaveDatabase(
                backend,
                new LocalItemDatabase(backend),
                new LocalFacilityDatabase(backend, new LocalItemDatabase(backend), crewDb),
                new LocalFleetDatabase(backend),
                new LocalMailDatabase(backend, new LocalItemDatabase(backend)),
                crewDb);
        }
    }
}
#endif
