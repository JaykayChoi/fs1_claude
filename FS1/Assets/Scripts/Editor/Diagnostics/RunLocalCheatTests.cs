#if FS1_INCLUDE_LOCALBACKEND && (UNITY_EDITOR || DEVELOPMENT_BUILD)
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Backend.Dto;
using FS1.Backend.Local;
using FS1.Backend.Local.World;
using FS1.Models;
using FS1.Network;
using FS1.Network.Clients;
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
    // Cheat localbackend tests — verifies the dev-only LocalCheatBackend (Phase 5; the localbackend
    // mirror of go route/cheat/cheat.go + mail.go). Mirrors RunLocalMailMutationTests for the
    // harness (a REAL LocalBackend keyed to a DEDICATED test SteamID, a New-Game save, raw-seed /
    // inspect via OwnRaw, the drain ordering), plus the cheat-specific surface:
    //   - cheat item grant/consume drives the SHARED LocalItemModel and publishes an
    //     ItemStatusEvent (the localbackend ItemStore bridge — the runner subscribes the event to prove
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

        // A real, facility-type CMS item_no (its CmsItemRow.FacilityNoRows non-empty so the L1
        // router can resolve a facility_no) — the facility-grant cheat path. 0 when CMS has none
        // (FC-1: the runner then FAILS loudly rather than skipping the facility/crew suite).
        private static int facilityItemNo;

        // A real, facility-type CMS item_no whose mapped facility is a STORAGE facility (so its
        // InitialOpt is {"level":1}) — the G-13 storage-level assertion. 0 when CMS has none.
        private static int storageFacilityItemNo;

        // A real, facility-type CMS item_no with an UNCAPPED per-type MaxAmount (0 or ≥3) — the
        // L-2 amount=3 fan-out (a capped facility would over-cap-drop the amount-3 grant whole).
        private static int uncappedFacilityItemNo;

        // A real, crew-type CMS item_no (CrewNoRows non-empty) — the crew-grant cheat path.
        private static int crewItemNo;

        // The resolved crew_no the crewItemNo grants (CrewNoRows[0].No) — the value G-6/G-14
        // assert appears in the CrewStore / crews table.
        private static int crewGrantNo;

        // A real, Exp-type CMS item_no — the D2 "exp stays a vault currency" path. In the
        // localbackend there is no vaults table (ItemTypeEx folds vault items into `items`), so an exp grant must
        // land in the items table, never facilities/crews. 0 when CMS has none.
        private static int expItemNo;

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

            // FC-1 loud CMS-presence gate: the facility/crew/exp grant suite is data-driven, so
            // resolve a real facility-type, crew-type, and exp CMS item up front and FAIL LOUDLY
            // (not a vacuous skip) when one is absent — a removed CMS item must turn the suite red,
            // not silently green.
            facilityItemNo = ResolveFacilityItemNo();
            if (facilityItemNo == 0)
            {
                Debug.LogError("✗ FC-1: no Facility-type CMS item with a FacilityNo mapping — " +
                    "cannot run facility-grant cheat tests");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }
            storageFacilityItemNo = ResolveStorageFacilityItemNo();
            if (storageFacilityItemNo == 0)
            {
                Debug.LogError("✗ FC-1: no Facility-type CMS item mapping to a Storage facility — " +
                    "cannot run the G-13 storage-level assertion");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }
            uncappedFacilityItemNo = ResolveUncappedFacilityItemNo();
            if (uncappedFacilityItemNo == 0)
            {
                Debug.LogError("✗ FC-1: no Facility-type CMS item with MaxAmount 0 or ≥3 — " +
                    "cannot run the L-2 amount=3 fan-out test");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }
            (crewItemNo, crewGrantNo) = ResolveCrewItemNo();
            if (crewItemNo == 0)
            {
                Debug.LogError("✗ FC-1: no Crew-type CMS item with a CrewNo mapping — " +
                    "cannot run crew-grant cheat tests");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }
            expItemNo = ResolveExpItemNo();
            if (expItemNo == 0)
            {
                Debug.LogError("✗ FC-1: no Exp-type CMS item — cannot run the D2 exp-grant test");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }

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

            await Run("CheatDelUniqueItem: 유니크 인스턴스 삭제 → 행 제거 + amount0 ItemStatusEvent",
                TestCheatDelUniqueItem, v => passed += v, e => failed += e);

            await Run("CheatDelUniqueItem reject: 존재하지 않는 item_id → ItemNotFound",
                TestCheatDelUniqueItemMissingRejects, v => passed += v, e => failed += e);

            await Run("CheatDelUniqueItem reject: 스택(비유니크) item_id → InvalidParamIgnored + 스택 불변",
                TestCheatDelUniqueItemStackRejects, v => passed += v, e => failed += e);

            await Run("CheatMail: 메일 삽입 → 재로드 후 surfaced + 첨부 비어있지 않음",
                TestCheatMailSurfacesAndPersists, v => passed += v, e => failed += e);

            await Run("CheatPendingMail: 다음 로드에서 resolve + CMS/지정 첨부 비어있지 않음",
                TestCheatPendingMailResolvesNonEmpty, v => passed += v, e => failed += e);

            // --- Facility/crew/exp grant pipeline (L-1, L-2, L-3, L-4, L-5 + G-6/8/13/14) ---

            await Run("L-1 CheatItem 시설지급: facilities 행(minted id+opt), items 0행, " +
                "FacilityBuy 발행, 모델 갱신 (G-8 id parity, G-13 storage level==1)",
                TestCheatFacilityGrant, v => passed += v, e => failed += e);

            await Run("L-2 CheatItem 시설 amount=3: 3 facilities 행 + 3 FacilityBuy 발행 + 3 distinct id",
                TestCheatFacilityGrantAmountThree, v => passed += v, e => failed += e);

            await Run("L-3 CheatItem 크루지급: crews 행, CrewHire 발행(NOT CrewStatus), 모델 갱신, items 0행 " +
                "(G-6 CrewStore end-to-end)",
                TestCheatCrewGrant, v => passed += v, e => failed += e);

            await Run("L-3b CheatItem 크루 초과지급(H1): amount>MaxAmount → 통째 드롭(crews 0행, CrewHire 미발행, items 0행)",
                TestCheatCrewOverCapDropsWhole, v => passed += v, e => failed += e);

            await Run("L-4 CheatItem exp지급: items 테이블 증가(localbackend vault 미러), facilities/crews 0행",
                TestCheatExpGrant, v => passed += v, e => failed += e);

            await Run("L-5 CheatItem 음수 시설/크루(DD3): FacilityCrewDecUnsupported(이름확인), DB/모델 불변",
                TestCheatFacilityCrewNegativeRejects, v => passed += v, e => failed += e);

            await Run("G-14 크루 보존: 기존 크루 2 + cheat 3번째 → raw crews 3 + CrewStore 3 (INSERT-OR-REPLACE 미발생)",
                TestCheatCrewRetention, v => passed += v, e => failed += e);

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
                throw new Exception("grant did not publish an ItemStatusEvent (the localbackend bridge)");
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

        // cheat/delUniqueItem deletes one unique instance by item_id (the inverse of
        // newUniqueItem): the items row is gone, the shared model dropped the entry, and an
        // ItemStatusEvent carries the removed item's post-state with amount 0 (so ItemStore drops
        // the cache entry by id). Skips (passes) when CMS has no unique item.
        private static async UniTask TestCheatDelUniqueItem()
        {
            if (uniqueItemNo == 0)
            {
                Debug.Log("  (skipped: CMS has no unique-type item)");
                return;
            }

            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId) = await NewBackendWithSave();

            // Mint one unique instance so there is a concrete item_id to delete.
            NetworkResponse<CheatNewUniqueItem> mint =
                await cheat.CheatNewUniqueItemAsync(new ItemNo(uniqueItemNo));
            if (!mint.IsSuccess || mint.Data.ItemStatus == null || mint.Data.ItemStatus.Count == 0)
            {
                throw new Exception("setup: newUniqueItem mint should succeed with a post-state row");
            }
            ItemId mintedId = mint.Data.ItemStatus[0].Id;
            long mintedItemId = (long)(ulong)mintedId;

            int beforeRows = await ItemRowCountFromDb(backend, userId, uniqueItemNo);
            if (beforeRows < 1)
            {
                throw new Exception($"setup: expected ≥1 unique row, got {beforeRows}");
            }

            ItemStatusEvent captured = null;
            Action<ItemStatusEvent> handler = e => captured = e;
            bus.Subscribe(handler);
            NetworkResponse<CheatDelUniqueItem> res;
            try
            {
                res = await cheat.CheatDelUniqueItemAsync(mintedId);
            }
            finally
            {
                bus.Unsubscribe(handler);
            }

            if (!res.IsSuccess)
            {
                throw new Exception("cheat delUniqueItem should succeed");
            }
            if (captured == null)
            {
                throw new Exception("delUniqueItem did not publish an ItemStatusEvent (the localbackend bridge)");
            }
            Item ev = captured.Items.FirstOrDefault(i => i.Id.Equals(mintedId));
            if (ev == null)
            {
                throw new Exception("ItemStatusEvent has no entry for the deleted item_id");
            }
            if ((long)ev.Amount != 0)
            {
                throw new Exception(
                    $"ItemStatusEvent post-state amount={(long)ev.Amount}, want 0 (removal)");
            }

            // The items row is gone (one fewer row for the unique item_no).
            int afterRows = await ItemRowCountFromDb(backend, userId, uniqueItemNo);
            if (afterRows != beforeRows - 1)
            {
                throw new Exception(
                    $"unique item rows={afterRows}, want before({beforeRows})-1 after delete");
            }
            // The deleted item_id specifically no longer exists.
            if (await ItemIdExistsInDb(userId, mintedItemId))
            {
                throw new Exception($"deleted item_id {mintedItemId} still present in items table");
            }
            // The shared model dropped the entry too (model == DB).
            if (itemModel.ToStatusDtos().Any(i => i.Id.Equals(mintedId)))
            {
                throw new Exception("deleted item_id still present in the shared item model");
            }
        }

        // cheat/delUniqueItem on a NONEXISTENT item_id rejects ItemNotFound (go's MapByItemId miss),
        // and nothing is mutated. Uses a clearly-absent id so the model lookup misses.
        private static async UniTask TestCheatDelUniqueItemMissingRejects()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId) = await NewBackendWithSave();

            EErrorCode? code = null;
            NetworkResponse<CheatDelUniqueItem> res = await cheat.CheatDelUniqueItemAsync(
                (ItemId)(ulong)999999999L, null, p => code = p.Code);
            AssertReject(res.IsSuccess, code, EErrorCode.ItemNotFound);
        }

        // cheat/delUniqueItem on a NON-UNIQUE (stackable) item_id rejects InvalidParamIgnored
        // (go: item.ToUniqueItem() == nil → "not unique item"), and the stack is unchanged. The
        // model lookup FINDS the item_id (it exists — a missing id is the TestCheatDelUniqueItemMissingRejects
        // case), but the CMS type is not unique, so the reject fires before any DB write.
        //
        // To seed a known stack item_id in the model, we grant the stackItemNo (+1) and read back
        // the resulting item_id from the shared items model. That item_id is then passed to
        // CheatDelUniqueItemAsync; the call must fail with InvalidParamIgnored, and the stack
        // amount must be unchanged after the rejection.
        //
        // Go parity: handleDelUniqueItem line `uitem := item.ToUniqueItem(); if uitem == nil →
        // CodeInvalidParamIgnored "not unique item"` — the localbackend guard is the symmetric check
        // `!ItemTypeEx.IsUniqueType(ir.ItemType)` in LocalCheatBackend.CheatDelUniqueItemAsync.
        private static async UniTask TestCheatDelUniqueItemStackRejects()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId) = await NewBackendWithSave();

            // Grant the stack item so the model holds a concrete entry with a real item_id that
            // CheatDelUniqueItemAsync can find via FindById. Without a prior grant the new-game
            // seed may or may not hold a row for this item_no; a grant guarantees one is present.
            const long grant = 1;
            NetworkResponse<CheatItem> grantRes =
                await cheat.CheatItemAsync(new ItemNo(stackItemNo), grant);
            if (!grantRes.IsSuccess)
            {
                throw new Exception("setup: stack grant should succeed before the non-unique reject test");
            }

            // Find the granted stack item's item_id in the shared model (the item_no we granted).
            // Stack items fold by item_no (one row per type), so there is exactly one entry; we
            // just need its instance item_id so we can pass it as an ItemId to CheatDelUniqueItemAsync.
            ItemId stackItemId = default;
            bool found = false;
            foreach (Item it in itemModel.ToStatusDtos())
            {
                if ((int)it.No == stackItemNo)
                {
                    stackItemId = it.Id;
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                throw new Exception(
                    $"setup: stack item_no {stackItemNo} not found in the shared model after grant");
            }

            long amountBefore = await ItemAmountFromDb(backend, userId, stackItemNo);

            // Call delUniqueItem with the stack item's item_id — the model finds the entry (not a
            // missing-id miss), but the CMS type check fires → InvalidParamIgnored.
            EErrorCode? code = null;
            NetworkResponse<CheatDelUniqueItem> res = await cheat.CheatDelUniqueItemAsync(
                stackItemId, null, p => code = p.Code);
            AssertReject(res.IsSuccess, code, EErrorCode.InvalidParamIgnored);

            // The stack must be unchanged: no row was deleted, the amount is the same as before.
            long amountAfter = await ItemAmountFromDb(backend, userId, stackItemNo);
            if (amountAfter != amountBefore)
            {
                throw new Exception(
                    $"stack amount changed after InvalidParamIgnored reject: before={amountBefore} after={amountAfter} " +
                    "(reject must not mutate the DB)");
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

        // --- Facility/crew/exp grant pipeline test bodies (L-1..L-5 + G-6/8/13/14) ---

        // L-1: cheat a facility-type item (amount 1). The L1 router lands it in the facilities
        // table (a minted facility_id + InitialOpt), creates ZERO items rows, publishes one
        // L2C.FacilityBuy (the localbackend DispatchResponseEffects bridge), and mirrors it into the
        // facility model. G-8: the raw facilities.facility_id equals the published DTO's id and is
        // non-zero (the single-id source). G-13: a real FacilityStore subscribed to the bus has
        // PlacedStorageLevel == 1 after ingesting the FacilityBuy for a storage-type facility —
        // proving the in-memory storage-level field (not just the raw DB opt JSON) reflects the
        // grant.
        private static async UniTask TestCheatFacilityGrant()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId) = await NewBackendWithSave();

            // Use the STORAGE facility item so the SAME case exercises both the generic facility
            // grant (L-1) AND the storage-level assertion (G-13) — InitialOpt for a storage
            // facility is {"level":1}, so the model's storage-level parse resolves to 1.
            int itemNo = storageFacilityItemNo;
            int facilityNo = CmsManager.GetItem(itemNo).FacilityNoRows[0].No;

            FacilityBuy capturedBuy = null;
            Action<FacilityBuy> handler = b => capturedBuy = b;
            bus.Subscribe(handler);
            NetworkResponse<CheatItem> res;
            try
            {
                res = await cheat.CheatItemAsync(new ItemNo(itemNo), 1);
            }
            finally
            {
                bus.Unsubscribe(handler);
            }

            if (!res.IsSuccess)
            {
                throw new Exception("cheat facility grant should succeed");
            }
            // The CheatItem ACK carries NO items post-state (a facility never lands in items).
            if (res.Data.ItemStatus == null || res.Data.ItemStatus.Count != 0)
            {
                throw new Exception(
                    $"facility grant ACK ItemStatus count={(res.Data.ItemStatus?.Count ?? -1)}, want 0");
            }
            if (capturedBuy == null || capturedBuy.Facility == null)
            {
                throw new Exception("facility grant did not publish a FacilityBuy event");
            }
            if ((int)capturedBuy.Facility.No != facilityNo)
            {
                throw new Exception(
                    $"FacilityBuy.Facility.No={(int)capturedBuy.Facility.No}, want {facilityNo}");
            }
            long eventFacilityId = (long)(ulong)capturedBuy.Facility.Id;

            // Raw DB: exactly one facilities row for this facility_no, 0 items rows for the item_no.
            (long rawFacilityId, int facilityRowCount) =
                await FacilityRowFromDb(userId, facilityNo);
            if (facilityRowCount != 1)
            {
                throw new Exception(
                    $"facilities rows for facility_no {facilityNo}: {facilityRowCount}, want 1");
            }
            int itemRows = await ItemRowCountFromDb(backend, userId, itemNo);
            if (itemRows != 0)
            {
                throw new Exception(
                    $"facility grant created {itemRows} items rows for item_no {itemNo}, want 0 " +
                    "(the L1 router must never write a facility into items)");
            }

            // G-8: raw facility_id == published DTO id, and is non-zero (single-id source).
            if (rawFacilityId == 0 || rawFacilityId != eventFacilityId)
            {
                throw new Exception(
                    $"G-8 id parity: raw facilities.facility_id={rawFacilityId}, " +
                    $"FacilityBuy.Facility.Id={eventFacilityId} (must be equal and non-zero)");
            }

            // G-13 storage level: a granted facility lands in state=Inventory (a grant does not
            // place it), so its opt is the InitialOpt {"level":1}. Two checks together prove the
            // storage level is carried at the MODEL level, not merely as a raw opt string:
            //   (a) the persisted facilities.opt == InitialOptFor(storage) == {"level":1}; and
            //   (b) the SAME parse FacilityStore.PlacedStorageLevel uses yields 1 — exercised by
            //       feeding a Placed-state Facility carrying that opt into a real FacilityStore
            //       (PlacedStorageLevel only counts State>=Placed, and a grant is Inventory, so a
            //       Placed copy is the in-memory-model storage-level proof the plan's G-13 wants).
            string rawOpt = await FacilityOptFromDb(userId, rawFacilityId);
            string wantOpt = LocalFacilityDatabase.InitialOptFor(
                new CmsProvider().GetFacility((FacilityNo)facilityNo));
            if (rawOpt != wantOpt)
            {
                throw new Exception(
                    $"G-13: raw facilities.opt='{rawOpt}', want InitialOpt '{wantOpt}'");
            }
            var levelBus = new NetworkEventBus();
            var facilityStore = new FacilityStore(
                levelBus, new StubLobbyClient(), new CmsProvider());
            try
            {
                // A Placed copy of the granted facility (same no + opt) so PlacedStorageLevel can
                // see it — the model's parsed storage-level, not the raw JSON.
                levelBus.Publish(new FacilityBuy
                {
                    Facility = new Facility
                    {
                        Id = capturedBuy.Facility.Id,
                        No = (FacilityNo)facilityNo,
                        State = EFacilityState.Placed,
                        Opt = rawOpt,
                    },
                });
                int? storeLevel = facilityStore.PlacedStorageLevel;
                if (storeLevel != 1)
                {
                    throw new Exception(
                        $"G-13 storage level: FacilityStore.PlacedStorageLevel={storeLevel}, want 1 " +
                        "(the model/store storage-level parse of the granted opt)");
                }
            }
            finally
            {
                facilityStore.Dispose();
            }
        }

        // L-2: cheat the same facility-type item with amount=3 → THREE facilities rows (three
        // distinct minted ids) and THREE FacilityBuy events (the DD1 fan-out, one per minted
        // facility). Uses a non-storage-or-storage facility item; the per-type MaxAmount cap must
        // allow ≥3 (storage facilities are capped at 1, so this uses the GENERIC facility item,
        // which is uncapped or amply capped).
        private static async UniTask TestCheatFacilityGrantAmountThree()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId) = await NewBackendWithSave();

            // Use the UNCAPPED facility item (MaxAmount 0 or ≥3) — a capped facility (House /
            // Storage, MaxAmount 1) would over-cap-drop the whole amount-3 grant.
            int itemNo = uncappedFacilityItemNo;
            int facilityNo = CmsManager.GetItem(itemNo).FacilityNoRows[0].No;

            var buys = new List<FacilityBuy>();
            Action<FacilityBuy> handler = b => buys.Add(b);
            bus.Subscribe(handler);
            NetworkResponse<CheatItem> res;
            try
            {
                res = await cheat.CheatItemAsync(new ItemNo(itemNo), 3);
            }
            finally
            {
                bus.Unsubscribe(handler);
            }

            if (!res.IsSuccess)
            {
                throw new Exception("cheat facility grant amount=3 should succeed");
            }
            if (buys.Count != 3)
            {
                throw new Exception($"FacilityBuy events published={buys.Count}, want 3 (fan-out)");
            }
            // Three distinct minted facility ids on the events.
            var eventIds = new HashSet<long>();
            foreach (FacilityBuy b in buys)
            {
                eventIds.Add((long)(ulong)b.Facility.Id);
            }
            if (eventIds.Count != 3)
            {
                throw new Exception($"distinct FacilityBuy ids={eventIds.Count}, want 3");
            }

            // Raw DB: three facilities rows with three distinct ids.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                List<long> ids = raw.QueryScalars<long>(
                    "SELECT facility_id FROM facilities WHERE user_id = ? AND facility_no = ?",
                    userId, facilityNo);
                if (ids.Count != 3)
                {
                    throw new Exception($"facilities rows for facility_no {facilityNo}: {ids.Count}, want 3");
                }
                var dbIds = new HashSet<long>(ids);
                if (dbIds.Count != 3)
                {
                    throw new Exception($"distinct facilities ids in DB={dbIds.Count}, want 3");
                }
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
        }

        // L-3 + G-6: cheat a crew-type item → ONE crews row, ZERO items rows, and a published
        // L2C.CrewHire (NOT CrewStatus — that handler full-replaces the cache). G-6: a REAL
        // CrewStore subscribed to the bus contains the granted crew_no after ingesting the
        // CrewHire (proving the CrewHire→HandleCrewHire→UpsertCrews wiring, not a wrong handler).
        private static async UniTask TestCheatCrewGrant()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId) = await NewBackendWithSave();

            // A real CrewStore on the bus (G-6 end-to-end).
            var crewStore = new CrewStore(bus, new StubLobbyClient());

            CrewHire capturedHire = null;
            CrewStatus capturedStatus = null;
            Action<CrewHire> hireHandler = h => capturedHire = h;
            Action<CrewStatus> statusHandler = s => capturedStatus = s;
            bus.Subscribe(hireHandler);
            bus.Subscribe(statusHandler);
            NetworkResponse<CheatItem> res;
            try
            {
                res = await cheat.CheatItemAsync(new ItemNo(crewItemNo), 1);
            }
            finally
            {
                bus.Unsubscribe(hireHandler);
                bus.Unsubscribe(statusHandler);
            }

            if (!res.IsSuccess)
            {
                throw new Exception("cheat crew grant should succeed");
            }
            // CrewHire published, NOT CrewStatus (the full-replace load packet).
            if (capturedHire == null || capturedHire.Crew == null)
            {
                throw new Exception("crew grant did not publish a CrewHire event");
            }
            if (capturedStatus != null)
            {
                throw new Exception(
                    "crew grant published CrewStatus — it must publish CrewHire only " +
                    "(CrewStatus full-replaces the crew cache)");
            }
            if ((int)capturedHire.Crew.No != crewGrantNo)
            {
                throw new Exception(
                    $"CrewHire.Crew.No={(int)capturedHire.Crew.No}, want {crewGrantNo}");
            }

            // G-6: the CrewStore contains the granted crew_no (CrewHire → UpsertCrews).
            if (!CrewStoreContains(crewStore, crewGrantNo))
            {
                throw new Exception(
                    $"G-6: CrewStore.Crews does not contain crew_no {crewGrantNo} after CrewHire " +
                    "(the CrewHire→HandleCrewHire→UpsertCrews wiring failed)");
            }

            // Raw DB: one crews row for the crew_no, 0 items rows for the item_no.
            int crewRows = await CrewRowCountFromDb(userId, crewGrantNo);
            if (crewRows != 1)
            {
                throw new Exception($"crews rows for crew_no {crewGrantNo}: {crewRows}, want 1");
            }
            int itemRows = await ItemRowCountFromDb(backend, userId, crewItemNo);
            if (itemRows != 0)
            {
                throw new Exception(
                    $"crew grant created {itemRows} items rows for item_no {crewItemNo}, want 0");
            }
        }

        // L-3b (H1): a crew grant whose amount EXCEEDS the crew's MaxAmount must DROP THE WHOLE
        // grant — no crews row, no CrewHire, no items row — mirroring the server, where
        // finalizeFacilityOrCrewActionInc runs cms.CanIncItemAmount(owned, amount, MaxAmount) for
        // crew and rejects an over-cap grant. Before the H1 fix the localbackend GrantCrew ignored
        // `amount` and granted one crew for ANY amount (a localbackend-only cap bypass). A typical crew
        // is MaxAmount 1, so amount = MaxAmount+1 over an unowned crew over-caps; an UNLIMITED crew
        // (MaxAmount 0) has no cap so the over-cap premise does not apply — skip it loudly.
        private static async UniTask TestCheatCrewOverCapDropsWhole()
        {
            long maxAmount = CmsManager.GetItem(crewItemNo).MaxAmount;
            if (maxAmount == 0)
            {
                Debug.Log(
                    $"  (L-3b N/A: crew item_no {crewItemNo} is uncapped (MaxAmount 0) — " +
                    "over-cap drop does not apply to an unlimited crew)");
                return;
            }
            long overAmount = maxAmount + 1;

            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId) = await NewBackendWithSave();

            CrewHire capturedHire = null;
            Action<CrewHire> hireHandler = h => capturedHire = h;
            bus.Subscribe(hireHandler);
            NetworkResponse<CheatItem> res;
            try
            {
                res = await cheat.CheatItemAsync(new ItemNo(crewItemNo), overAmount);
            }
            finally
            {
                bus.Unsubscribe(hireHandler);
            }

            // No CrewHire published — the over-cap grant was dropped whole.
            if (capturedHire != null)
            {
                throw new Exception(
                    $"over-cap crew grant (amount {overAmount} > MaxAmount {maxAmount}) published a " +
                    "CrewHire; it must drop the whole grant (no event)");
            }
            // No crews row, no items row — the localbackend path matches the go server's reject by granting
            // nothing (the success ACK with no entity mirrors the facility over-cap convention).
            int crewRows = await CrewRowCountFromDb(userId, crewGrantNo);
            if (crewRows != 0)
            {
                throw new Exception(
                    $"over-cap crew grant created {crewRows} crews rows for crew_no {crewGrantNo}, want 0");
            }
            int itemRows = await ItemRowCountFromDb(backend, userId, crewItemNo);
            if (itemRows != 0)
            {
                throw new Exception(
                    $"over-cap crew grant created {itemRows} items rows for item_no {crewItemNo}, want 0");
            }
        }

        // L-4 (D2): cheat an Exp-type item. Exp stays a "vault currency" — localbackend there is no
        // separate vaults table (ItemTypeEx folds vault items into `items`), so an exp grant must
        // increment the items table and create NO facility/crew rows. Asserts the items amount
        // rose by the grant and the facilities/crews tables are untouched by this item_no.
        private static async UniTask TestCheatExpGrant()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId) = await NewBackendWithSave();

            const long grant = 50;
            long beforeDb = await ItemAmountFromDb(backend, userId, expItemNo);
            int facilitiesBefore = await TableRowCount(userId, "facilities");
            int crewsBefore = await TableRowCount(userId, "crews");

            NetworkResponse<CheatItem> res = await cheat.CheatItemAsync(new ItemNo(expItemNo), grant);
            if (!res.IsSuccess)
            {
                throw new Exception("cheat exp grant should succeed");
            }

            long afterDb = await ItemAmountFromDb(backend, userId, expItemNo);
            if (afterDb != beforeDb + grant)
            {
                throw new Exception(
                    $"exp items amount={afterDb}, want before({beforeDb})+grant({grant})");
            }
            int facilitiesAfter = await TableRowCount(userId, "facilities");
            int crewsAfter = await TableRowCount(userId, "crews");
            if (facilitiesAfter != facilitiesBefore || crewsAfter != crewsBefore)
            {
                throw new Exception(
                    $"exp grant changed facilities ({facilitiesBefore}->{facilitiesAfter}) or " +
                    $"crews ({crewsBefore}->{crewsAfter}); exp must route to items only");
            }
        }

        // L-5 (G-11, DD3): a NEGATIVE-amount facility/crew cheat is rejected with the NAMED serr
        // code FacilityCrewDecUnsupported (not InvalidParam / InvalidParamIgnored), and NOTHING is
        // mutated — no facilities/crews/items rows change (the reject runs before the first await,
        // against the CMS type). Asserts the named code for BOTH a facility and a crew item.
        private static async UniTask TestCheatFacilityCrewNegativeRejects()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId) = await NewBackendWithSave();

            int facilitiesBefore = await TableRowCount(userId, "facilities");
            int crewsBefore = await TableRowCount(userId, "crews");

            // Facility negative → FacilityCrewDecUnsupported (by name).
            EErrorCode? facCode = null;
            NetworkResponse<CheatItem> facRes = await cheat.CheatItemAsync(
                new ItemNo(facilityItemNo), -1, 0, null, p => facCode = p.Code);
            AssertReject(facRes.IsSuccess, facCode, EErrorCode.FacilityCrewDecUnsupported);

            // Crew negative → same named code.
            EErrorCode? crewCode = null;
            NetworkResponse<CheatItem> crewRes = await cheat.CheatItemAsync(
                new ItemNo(crewItemNo), -1, 0, null, p => crewCode = p.Code);
            AssertReject(crewRes.IsSuccess, crewCode, EErrorCode.FacilityCrewDecUnsupported);

            // No DB mutation (the reject precedes any persist).
            int facilitiesAfter = await TableRowCount(userId, "facilities");
            int crewsAfter = await TableRowCount(userId, "crews");
            if (facilitiesAfter != facilitiesBefore || crewsAfter != crewsBefore)
            {
                throw new Exception(
                    $"negative facility/crew reject mutated DB: facilities {facilitiesBefore}->" +
                    $"{facilitiesAfter}, crews {crewsBefore}->{crewsAfter} (must be unchanged)");
            }
        }

        // G-14 crew-retention (the localbackend analogue of the online C-4 guard): seed 2 crew rows
        // (raw), grant a 3rd via cheat, drain, and assert ALL THREE are present both in the raw
        // crews table AND in a real CrewStore that ingested the load + the grant — proving the
        // grant does NOT INSERT-OR-REPLACE-wipe the previously-owned crew (the additive
        // UpsertCrews path). The two seeded crew_nos are chosen distinct from the granted one.
        private static async UniTask TestCheatCrewRetention()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalCheatBackend cheat,
                LocalItemModel itemModel, long userId) = await NewBackendWithSave();

            // Two pre-owned crew_nos distinct from the one the cheat grants. Pick small synthetic
            // nos that the New-Game seed does not already own (probe + raw-insert below).
            int seededA = PickUnownedCrewNo(userId, crewGrantNo, 0);
            int seededB = PickUnownedCrewNo(userId, crewGrantNo, seededA);
            await SeedCrewRow(userId, seededA);
            await SeedCrewRow(userId, seededB);

            // A real CrewStore seeded with the two pre-owned crews via a CrewStatus load (the
            // full-snapshot path), then the cheat grant must ADD the 3rd, not replace.
            var crewStore = new CrewStore(bus, new StubLobbyClient());
            bus.Publish(new CrewStatus
            {
                Crews = new List<Crew>
                {
                    new Crew { No = (CrewNo)seededA },
                    new Crew { No = (CrewNo)seededB },
                },
            });

            NetworkResponse<CheatItem> res = await cheat.CheatItemAsync(new ItemNo(crewItemNo), 1);
            if (!res.IsSuccess)
            {
                throw new Exception("cheat crew grant (retention) should succeed");
            }

            // Raw crews table holds all three.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                foreach (int no in new[] { seededA, seededB, crewGrantNo })
                {
                    int c = raw.ExecuteScalar<int>(
                        "SELECT COUNT(*) FROM crews WHERE user_id = ? AND crew_no = ?", userId, no);
                    if (c != 1)
                    {
                        throw new Exception(
                            $"G-14: raw crews missing crew_no {no} (count={c}, want 1) — a grant " +
                            "must not wipe previously-owned crew");
                    }
                }
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            // CrewStore holds all three (the additive UpsertCrews path).
            foreach (int no in new[] { seededA, seededB, crewGrantNo })
            {
                if (!CrewStoreContains(crewStore, no))
                {
                    throw new Exception(
                        $"G-14: CrewStore missing crew_no {no} after grant — CrewHire must be " +
                        "additive (UpsertCrews), never a full-replace");
                }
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
            var trackModel = new LocalTrackModel();
            var trackDb = new LocalTrackDatabase(backend, itemDb);
            var trackFleetModel = new LocalFleetModel();
            var trackCrewModel = new LocalCrewModel();
            var track = new LocalTrackBackend(
                backend, bus, trackDb, cms,
                trackModel, itemModel, facilityModel, new LocalItemWorld(itemModel, cms),
                new LocalTrackWorld(backend, trackDb, cms, trackModel, itemModel, facilityModel,
                    trackFleetModel, trackCrewModel, new LocalUserModel()));
            var mailModel = new LocalMailModel();
            var mail = new LocalMailBackend(
                backend, bus, mailDb, cms, mailModel, facilityModel, new LocalCrewModel(),
                track, new LocalItemWorld(itemModel, cms), new LocalMailWorld(mailModel, cms));
            // Load the mail model so a republish has the full mailbox (cheat insert + reload re-run
            // the loader anyway, but loading now matches the production login order).
            await mail.LoadAndPublishAsync();

            var crewModel = new LocalCrewModel();
            var fleetModel = new LocalFleetModel();
            var rebuilder = new LocalAssignmentRebuilder(backend, crewDb, crewModel, facilityModel, fleetModel, cms);
            var facilityBackend = new LocalFacilityBackend(
                backend, facilityDb, bus, cms, itemModel, facilityModel, track,
                crewModel, crewDb, rebuilder, fleetModel, facilityFleetDb, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalFacilityWorld(rebuilder));
            var cheat = new LocalCheatBackend(
                backend, bus, cms, itemModel, facilityModel, crewModel, itemDb, mailDb, mail,
                track, facilityBackend, new LocalItemWorld(itemModel, cms));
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
            var mailModel = new LocalMailModel();
            var mail = new LocalMailBackend(
                backend, bus, new LocalMailDatabase(backend, itemDb), new CmsProvider(),
                mailModel, new LocalFacilityModel(), new LocalCrewModel(),
                new LocalTrackBackend(backend, bus, new LocalTrackDatabase(backend, itemDb),
                    new CmsProvider(), new LocalTrackModel(), new LocalItemModel(),
                    new LocalFacilityModel(),
                    new LocalItemWorld(new LocalItemModel(), new CmsProvider()),
                    new LocalTrackWorld(backend, new LocalTrackDatabase(backend, itemDb),
                        new CmsProvider(), new LocalTrackModel(), new LocalItemModel(),
                        new LocalFacilityModel(), new LocalFleetModel(), new LocalCrewModel(),
                        new LocalUserModel())),
                    new LocalItemWorld(new LocalItemModel(), new CmsProvider()),
                    new LocalMailWorld(mailModel, new CmsProvider()));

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

        // Reports whether a specific item_id row exists in the items table (the delUniqueItem
        // post-delete assertion — the deleted instance must be gone). Raw keyed connection,
        // DrainAndResetPoolAsync before/after (the editor-crash guard).
        private static async UniTask<bool> ItemIdExistsInDb(long userId, long itemId)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            int count;
            using (var raw = OpenRaw())
            {
                count = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM items WHERE user_id = ? AND item_id = ?", userId, itemId);
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            return count > 0;
        }

        // The shared items model's current deobfuscated amount for an item_no (the cheat grant /
        // consume must mutate the SAME model the rest of the localbackend validates against).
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

        // Resolves a real facility-type CMS item_no whose row maps to at least one FacilityNo (so
        // the L1 router can resolve a facility_no). Returns 0 when none. Mirrors the go
        // findFacilityTypeItem find-or-fail helper.
        private static int ResolveFacilityItemNo()
        {
            foreach (CmsItemRow ir in CmsManager.GetAllItemRows())
            {
                if (ir == null || ir.IsInvalid())
                {
                    continue;
                }
                if (ItemTypeEx.IsFacilityType(ir.ItemType) &&
                    ir.FacilityNoRows != null && ir.FacilityNoRows.Count > 0)
                {
                    return ir.No;
                }
            }
            return 0;
        }

        // Resolves a facility-type CMS item_no whose mapped facility is a STORAGE facility (so its
        // InitialOpt is {"level":1}) — the G-13 storage-level assertion. Returns 0 when none.
        private static int ResolveStorageFacilityItemNo()
        {
            var cms = new CmsProvider();
            foreach (CmsItemRow ir in CmsManager.GetAllItemRows())
            {
                if (ir == null || ir.IsInvalid() || !ItemTypeEx.IsFacilityType(ir.ItemType))
                {
                    continue;
                }
                if (ir.FacilityNoRows == null || ir.FacilityNoRows.Count == 0)
                {
                    continue;
                }
                CmsFacilityRow frow = cms.GetFacility((FacilityNo)ir.FacilityNoRows[0].No);
                if (frow != null && frow.FacilityType == EFacilityType.Storage)
                {
                    return ir.No;
                }
            }
            return 0;
        }

        // Resolves a real crew-type CMS item_no whose row maps to ≥1 CrewNo AND is NOT a
        // New-Game default-seeded crew (a seeded crew is already owned, so a cheat grant of it is
        // an idempotent no-op — InsertCrewForGrant returns false, no CrewHire, the L-3/G-6/G-14
        // assertions would see nothing). Returns the (item_no, crew_no) pair, or (0, 0) when none.
        // Mirrors the go findCrewTypeItem helper, plus the default-exclusion the localbackend seed forces.
        private static (int, int) ResolveCrewItemNo()
        {
            var seeded = new HashSet<int>();
            foreach (CmsDefaultItemRow d in CmsManager.GetAllDefaultItemRows())
            {
                seeded.Add(d.ItemNo);
            }
            foreach (CmsItemRow ir in CmsManager.GetAllItemRows())
            {
                if (ir == null || ir.IsInvalid())
                {
                    continue;
                }
                if (ItemTypeEx.IsCrewType(ir.ItemType) &&
                    ir.CrewNoRows != null && ir.CrewNoRows.Count > 0 &&
                    !seeded.Contains(ir.No))
                {
                    return (ir.No, ir.CrewNoRows[0].No);
                }
            }
            return (0, 0);
        }

        // Resolves a real facility-type CMS item_no with an UNCAPPED (or amply-capped) per-type
        // MaxAmount (0 or ≥3) so the amount-3 fan-out (L-2) is not over-cap-dropped, AND mapping to
        // ≥1 FacilityNo. Returns 0 when none. (Storage / House facilities are capped at 1, so the
        // generic production/decoration facilities — MaxAmount 100000 — are the fan-out subjects.)
        private static int ResolveUncappedFacilityItemNo()
        {
            foreach (CmsItemRow ir in CmsManager.GetAllItemRows())
            {
                if (ir == null || ir.IsInvalid() || !ItemTypeEx.IsFacilityType(ir.ItemType))
                {
                    continue;
                }
                if (ir.FacilityNoRows == null || ir.FacilityNoRows.Count == 0)
                {
                    continue;
                }
                if (ir.MaxAmount == 0 || ir.MaxAmount >= 3)
                {
                    return ir.No;
                }
            }
            return 0;
        }

        // Resolves a real Exp-type CMS item_no (the D2 vault-currency path). Returns 0 when none.
        private static int ResolveExpItemNo()
        {
            foreach (CmsItemRow ir in CmsManager.GetAllItemRows())
            {
                if (ir == null || ir.IsInvalid())
                {
                    continue;
                }
                if (ir.ItemType == EItemType.Exp)
                {
                    return ir.No;
                }
            }
            return 0;
        }

        // Reads the (first facility_id, row count) for a facility_no via a raw keyed connection.
        // DrainAndResetPoolAsync before/after (the cheat ran a tx write + BackupVerifiedAsync, the
        // editor-crash guard).
        private static async UniTask<(long, int)> FacilityRowFromDb(long userId, int facilityNo)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            long firstId = 0;
            int count;
            using (var raw = OpenRaw())
            {
                List<long> ids = raw.QueryScalars<long>(
                    "SELECT facility_id FROM facilities WHERE user_id = ? AND facility_no = ?",
                    userId, facilityNo);
                count = ids.Count;
                if (count > 0)
                {
                    firstId = ids[0];
                }
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            return (firstId, count);
        }

        // Reads the opt JSON string for one facility_id via a raw keyed connection (the G-13
        // InitialOpt assertion). DrainAndResetPoolAsync before/after (the editor-crash guard).
        private static async UniTask<string> FacilityOptFromDb(long userId, long facilityId)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            string opt;
            using (var raw = OpenRaw())
            {
                opt = raw.ExecuteScalar<string>(
                    "SELECT opt FROM facilities WHERE user_id = ? AND facility_id = ?",
                    userId, facilityId);
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            return opt;
        }

        // Counts the crews rows for a crew_no via a raw keyed connection.
        private static async UniTask<int> CrewRowCountFromDb(long userId, int crewNo)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            int count;
            using (var raw = OpenRaw())
            {
                count = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM crews WHERE user_id = ? AND crew_no = ?", userId, crewNo);
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            return count;
        }

        // Counts all rows in a user-keyed table (facilities / crews) via a raw keyed connection —
        // the before/after invariant checks for the exp + negative-reject cases.
        private static async UniTask<int> TableRowCount(long userId, string table)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            int count;
            using (var raw = OpenRaw())
            {
                count = raw.ExecuteScalar<int>(
                    $"SELECT COUNT(*) FROM {table} WHERE user_id = ?", userId);
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            return count;
        }

        // Picks a crew_no NOT already owned by the user and distinct from `avoid1`/`avoid2`,
        // probing the crews table (the New-Game seed owns a couple of crews). Returns the first
        // free no in [1..200]. Throws if none is free (CMS has very few crews, so this never trips
        // in practice).
        private static int PickUnownedCrewNo(long userId, int avoid1, int avoid2)
        {
            using (var raw = OpenRaw())
            {
                for (int no = 1; no <= 200; no++)
                {
                    if (no == avoid1 || no == avoid2)
                    {
                        continue;
                    }
                    int owned = raw.ExecuteScalar<int>(
                        "SELECT COUNT(*) FROM crews WHERE user_id = ? AND crew_no = ?", userId, no);
                    if (owned == 0)
                    {
                        return no;
                    }
                }
            }
            throw new Exception("PickUnownedCrewNo: no free crew_no in [1..200]");
        }

        // Raw-seeds one crews row (an unassigned crew) — the pre-owned crew for the retention test.
        // DrainAndResetPoolAsync before/after (the editor-crash guard).
        private static async UniTask SeedCrewRow(long userId, int crewNo)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                raw.Execute(
                    "INSERT INTO crews (user_id, crew_no, assigned_id, ship_cabin_idx) " +
                    "VALUES (?, ?, 0, 0)",
                    userId, crewNo);
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
        }

        // True when the CrewStore's cache holds the given crew_no (the G-6/G-14 end-to-end check).
        private static bool CrewStoreContains(CrewStore store, int crewNo)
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

        // Minimal ILobbyClient stub for constructing the real Stores (CrewStore / FacilityStore /
        // ItemStore) the G-6/G-13/G-14 end-to-end checks subscribe to the bus. Every Store wires
        // OnSessionExpired in its ctor and unsubscribes in Dispose, so a real-but-do-nothing impl
        // is required; the tests drive the Stores exclusively through NetworkEventBus events, so no
        // Req* method is ever called (all throw). Mirrors the StubLobbyClient in RunLocalFacilityTests.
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
                new LocalMailDatabase(backend, new LocalItemDatabase(backend)));
        }
    }
}
#endif
