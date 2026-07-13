#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Backend.Dto;
using FS1.Backend.Local;
using FS1.Backend.Local.World;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
using UnityEditor;
using UnityEngine;
// `LocalBackend` is both a namespace (FS1.Backend.Local) and a type
// (FS1.Backend.Local.LocalBackend); inside this file the unqualified name binds to
// the namespace, so alias the type to use it unambiguously.
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;

namespace FS1.Editor.Diagnostics
{
    // Mail localbackend MUTATION tests — verifies the Read / Receive / ReceiveAll / Delete
    // authority added in Phase 3 (the localbackend mirrors of go route/mail/handleRead /
    // handleReceive / handleReceiveAll / handleDelete). Mirrors RunLocalMailLoadTests for the
    // harness (a REAL LocalBackend keyed to a DEDICATED test SteamID, raw-seed via OpenRaw,
    // the drain ordering), plus the two things only the mutation path needs: driving the real
    // LocalMailBackend through its public IMailBackend surface and asserting BOTH
    //   - MailStore-side state via the republished MailStatus (the backend re-loads + publishes
    //     after each mutation, the exact online re-fetch flow), and
    //   - ItemStore-side state via the published ItemDiffEvent (the GOTCHA bridge: the localbackend
    //     receive grants items and must publish ItemDiffEvent itself for ItemStore to update;
    //     this runner subscribes the event directly — the same delta payload ItemStore.HandleItem
    //     Diff applies additively — so it proves ItemStore would update with NO Store code change).
    //
    // Subject under test: LocalMailBackend (+ LocalMailDatabase write methods + the shared
    // LocalItemModel/LocalItemDatabase grant). The single LocalMailBackend instance is BOTH the
    // loader and the mutation authority, so each test loads first (LoadAndPublishAsync) then
    // mutates and asserts against the same in-memory model.
    //
    // CMS init is REQUIRED: receive resolves the granted item's type (stack vs unique) from the
    // CMS item row, and the attachment item_no must be a REAL CMS item. RunAllTests calls
    // CmsManager.Initialize() up front and picks a real stack item_no for the seeded attachment.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalMailMutation Tests".
    public static class RunLocalMailMutationTests
    {
        // Distinct from every other runner's TestSteamId so the runners never share a DB file.
        private const ulong TestSteamId = 5678901234567890UL;
        private const string ResultKey = "FS1.Test.RunLocalMailMutationTests.Result";

        // A real, stack-type CMS item_no used for seeded attachments (resolved in RunAllTests).
        private static int stackItemNo;

        // A real CMS mail-no for the seeded mails' cms_id (sender resolution succeeds).
        private static int cmsMailNo;

        // A real facility-type CMS item_no (FacilityNoRows non-empty) for facility-attachment
        // mails — the L-6 receive / L-7 receiveAll facility path. 0 when CMS has none (FC-1: the
        // runner then FAILS loudly rather than silently skipping the facility/crew mail tests).
        private static int facilityItemNo;

        // A real crew-type CMS item_no (CrewNoRows non-empty) + the crew_no it grants — the L-6
        // receive / L-7 receiveAll crew path.
        private static int crewItemNo;
        private static int crewGrantNo;

        [MenuItem("FS1/Test/Run LocalMailMutation Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalMailMutation 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            CmsManager.Initialize();

            // Resolve a real stack item_no (non-unique, belongs in the items table) for the
            // seeded attachment so the grant routes through the stack-merge path and the
            // ItemDiffEvent assertion uses a real type.
            stackItemNo = ResolveStackItemNo();
            if (stackItemNo == 0)
            {
                Debug.LogError("✗ no stack-type CMS item available — cannot run mutation tests");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }

            List<CmsMailRow> mailRows = CmsManager.GetAllMailRows().ToList();
            if (mailRows.Count == 0)
            {
                Debug.LogError("✗ CMS has no mail rows — cannot seed mails for mutation tests");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }
            cmsMailNo = mailRows[0].No;

            // FC-1 loud CMS-presence gate for the facility/crew attachment tests: resolve a real
            // facility-type + crew-type CMS item up front and FAIL LOUDLY when one is absent (a
            // removed CMS item must turn the suite red, not silently green).
            facilityItemNo = ResolveFacilityItemNo();
            if (facilityItemNo == 0)
            {
                Debug.LogError("✗ FC-1: no Facility-type CMS item with a FacilityNo mapping — " +
                    "cannot run the facility-attachment mail tests");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }
            (crewItemNo, crewGrantNo) = ResolveCrewItemNo();
            if (crewItemNo == 0)
            {
                Debug.LogError("✗ FC-1: no Crew-type CMS item with a CrewNo mapping — " +
                    "cannot run the crew-attachment mail tests");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }

            PlayerPrefs.DeleteKey(ResultKey);
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("Read: Unread→Read 플립 + 이미 Read 는 멱등 스킵",
                TestReadFlipsAndIdempotent, v => passed += v, e => failed += e);

            await Run("Receive: 아이템 지급 + RewardReceived + ItemDiffEvent 발행",
                TestReceiveGrantsAndPublishes, v => passed += v, e => failed += e);

            await Run("Receive reject: 이미 수령(RewardReceived) → MailAlreadyReceived",
                TestReceiveAlreadyReceivedRejects, v => passed += v, e => failed += e);

            await Run("Receive reject: 만료 메일 → MailExpired",
                TestReceiveExpiredRejects, v => passed += v, e => failed += e);

            await Run("Receive reject: 첨부 없음 → MailNoAttachment",
                TestReceiveNoAttachmentRejects, v => passed += v, e => failed += e);

            await Run("Receive reject: 보상이 보유 상한 초과 → ItemLimitExceeded(미지급)",
                TestReceiveOverCapRejects, v => passed += v, e => failed += e);

            await Run("ReceiveAll: 여러 메일 한 트랜잭션 수령 + 통합 ItemDiffEvent",
                TestReceiveAllMulti, v => passed += v, e => failed += e);

            await Run("ReceiveAll: 수령 가능 메일 없음 → 빈 성공",
                TestReceiveAllEmpty, v => passed += v, e => failed += e);

            await Run("Receive 적립훅: 첨부 지급이 GetItem 퀘스트로 same-tx 적립",
                TestReceiveAccumulatesGetItemQuest, v => passed += v, e => failed += e);

            await Run("Delete reject: 미수령+첨부 메일 → MailHasAttachment",
                TestDeleteUnreceivedWithAttachmentRejects, v => passed += v, e => failed += e);

            await Run("Delete: 첨부 없는 메일 삭제 성공(state=Deleted)",
                TestDeleteReceivableSucceeds, v => passed += v, e => failed += e);

            // --- Facility/crew attachment receive pipeline (L-6 receive, L-7 receiveAll) ---

            await Run("L-6 Receive 시설첨부: facilities 행 + FacilityBuy 발행 + items 0행 + RewardReceived",
                TestReceiveFacilityAttachment, v => passed += v, e => failed += e);

            await Run("L-6 Receive 크루첨부: crews 행 + CrewHire 발행(NOT CrewStatus) + items 0행 + RewardReceived",
                TestReceiveCrewAttachment, v => passed += v, e => failed += e);

            await Run("L-7 ReceiveAll 혼합(goods+시설+크루): 각 올바른 테이블 + FacilityBuy/CrewHire 발행",
                TestReceiveAllMixedFacilityCrew, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== LocalMailMutation 테스트 완료: {passed} passed, {failed} failed ===";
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

        // Read flips an Unread mail to Read; a second Read on the now-Read mail is an
        // idempotent no-op (still success, state stays Read). Asserts via the republished
        // MailStatus (the backend re-loads after the ACK).
        private static async UniTask TestReadFlipsAndIdempotent()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalMailBackend mail, long userId) =
                await NewBackendWithSave();

            const long mailId = 100;
            await SeedMail(userId, mailId, cmsMailNo, (int)EMailState.Unread, 0,
                Attachment(stackItemNo, 3));

            await DrainAndReload(backend, bus, mail);

            // First read: flip Unread -> Read.
            MailStatus afterRead = await CaptureStatus(bus, mail, () =>
                mail.ReadAsync(new List<MailId> { (MailId)(ulong)mailId }));
            Mail m = afterRead.Mails.First(x => (ulong)x.MailId == (ulong)mailId);
            if (m.State != EMailState.Read)
            {
                throw new Exception($"after Read, state={m.State}, want Read");
            }

            // Second read on the already-Read mail: idempotent success, still Read.
            NetworkResponse<MailRead> second =
                await mail.ReadAsync(new List<MailId> { (MailId)(ulong)mailId });
            if (!second.IsSuccess)
            {
                throw new Exception("idempotent second Read should succeed");
            }
            MailStatus refreshed = await CaptureStatus(bus, mail, () => mail.RefreshStatusAsync());
            Mail m2 = refreshed.Mails.First(x => (ulong)x.MailId == (ulong)mailId);
            if (m2.State != EMailState.Read)
            {
                throw new Exception($"after idempotent Read, state={m2.State}, want Read");
            }
        }

        // Receive grants the attachment into the items model/table, flips the mail to
        // RewardReceived, and publishes an ItemDiffEvent carrying the granted DELTA.
        private static async UniTask TestReceiveGrantsAndPublishes()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalMailBackend mail, long userId) =
                await NewBackendWithSave();

            const long mailId = 101;
            const long grantAmount = 7;
            await SeedMail(userId, mailId, cmsMailNo, (int)EMailState.Unread, 0,
                Attachment(stackItemNo, grantAmount));

            await DrainAndReload(backend, bus, mail);

            // Capture the items pre-state for the granted item_no (the seed may already include
            // it — the grant must ADD to it, the stack-merge).
            long before = await ItemAmountFromDb(backend, userId, stackItemNo);

            ItemDiffEvent capturedItemEvent = null;
            Action<ItemDiffEvent> itemHandler = e => capturedItemEvent = e;
            bus.Subscribe(itemHandler);
            MailStatus afterReceive;
            try
            {
                afterReceive = await CaptureStatus(bus, mail, () =>
                    mail.ReceiveAsync((MailId)(ulong)mailId));
            }
            finally
            {
                bus.Unsubscribe(itemHandler);
            }

            // Mail flipped to RewardReceived.
            Mail m = afterReceive.Mails.First(x => (ulong)x.MailId == (ulong)mailId);
            if (m.State != EMailState.RewardReceived)
            {
                throw new Exception($"after Receive, state={m.State}, want RewardReceived");
            }

            // ItemDiffEvent fired carrying the granted item's DELTA (proves ItemStore would
            // update — the same payload ItemStore.HandleItemDiff applies additively).
            if (capturedItemEvent == null)
            {
                throw new Exception("Receive did not publish an ItemDiffEvent (the localbackend bridge)");
            }
            Item granted = capturedItemEvent.Items.FirstOrDefault(i => (int)i.No == stackItemNo);
            if (granted == null)
            {
                throw new Exception(
                    $"ItemDiffEvent has no entry for granted item_no {stackItemNo}");
            }
            // It is a DELTA, so the amount is EXACTLY the granted amount (not the post-state
            // total) — independent of whatever the stack held before.
            if ((long)granted.Amount != grantAmount)
            {
                throw new Exception(
                    $"granted delta amount={(long)granted.Amount}, want exactly {grantAmount}");
            }

            // The items table reflects the grant: re-query via a fresh item load.
            long after = await ItemAmountFromDb(backend, userId, stackItemNo);
            if (after != before + grantAmount)
            {
                throw new Exception(
                    $"items table amount={after}, want before({before})+grant({grantAmount})={before + grantAmount}");
            }
        }

        // Receive 의 GetItem 적립 훅 (서버 D1 규칙의 localbackend 미러): 첨부 지급이 현재
        // GetItem 퀘스트 카운트로 same-tx 적립된다. 이 러너의 다른 테스트들은 track 모델이
        // 미로드인 LocalTrackBackend 를 와이어링만 하므로 적립이 no-op — 여기서만 로드된
        // track backend + fake 퀘스트(조건 = 첨부 stack item)로 검증한다.
        private static async UniTask TestReceiveAccumulatesGetItemQuest()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(
                backend, clock, new CmsProvider(), NewSaveDb(backend));
            NewSaveResult result =
                await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }
            long userId = result.SaveId.Value.Value;

            var bus = new NetworkEventBus();
            var itemModel = new LocalItemModel();
            var itemDb = new LocalItemDatabase(backend);
            List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
            itemModel.LoadFrom(itemRows);

            var facilityModel = new LocalFacilityModel();
            var trackModel = new LocalTrackModel();
            var trackCms = new CmsProvider();
            var trackDb = new LocalTrackDatabase(backend, itemDb);
            var trackFleetModel = new LocalFleetModel();
            var trackCrewModel = new LocalCrewModel();
            var trackBackend = new LocalTrackBackend(backend, bus,
                trackDb, trackCms,
                trackModel, itemModel, facilityModel,
                new LocalItemWorld(itemModel, new CmsProvider()),
                new LocalTrackWorld(backend, trackDb, trackCms, trackModel, itemModel, facilityModel,
                    trackFleetModel, trackCrewModel, new LocalUserModel()));
            trackBackend.QuestRowsOverride = new List<CmsMainQuestRow>
            {
                new CmsMainQuestRow
                {
                    No = 1,
                    TrackingType = ETrackingType.GetItem,
                    ConditionValue1 = stackItemNo,
                    QuestCount = 99,
                },
            };

            var mailModel = new LocalMailModel();
            var mail = new LocalMailBackend(
                backend, bus, new LocalMailDatabase(backend, itemDb),
                new CmsProvider(), mailModel, facilityModel, new LocalCrewModel(),
                trackBackend, new LocalItemWorld(itemModel, new CmsProvider()),
                new LocalMailWorld(mailModel, new CmsProvider()));

            const long mailId = 130;
            const long grantAmount = 7;
            await SeedMail(userId, mailId, cmsMailNo, (int)EMailState.Unread, 0,
                Attachment(stackItemNo, grantAmount));

            await DrainAndReload(backend, bus, mail);
            await trackBackend.LoadAndPublishAsync();

            // 적립 경로(ApplyAndPublish)는 온라인 패리티로 TrackDiffEvent 를 publish 한다.
            FS1.Network.TrackDiffEvent capturedTrack = null;
            Action<FS1.Network.TrackDiffEvent> trackHandler = e => capturedTrack = e;
            bus.Subscribe(trackHandler);
            try
            {
                NetworkResponse<MailReceive> res =
                    await mail.ReceiveAsync((MailId)(ulong)mailId);
                if (!res.IsSuccess)
                {
                    throw new Exception("Receive failed");
                }
            }
            finally
            {
                bus.Unsubscribe(trackHandler);
            }

            // (a) TrackDiffEvent 발행 + 첨부 수량만큼 적립 delta.
            if (capturedTrack == null || capturedTrack.TrackDiff?.MainQuest == null ||
                capturedTrack.TrackDiff.MainQuest.Count != grantAmount)
            {
                throw new Exception($"receive should accumulate +{grantAmount}, got " +
                    $"count={capturedTrack?.TrackDiff?.MainQuest?.Count}");
            }

            // (b) same-tx 영속화 (mail tx 와 함께 main_quests upsert).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                long dbCount = raw.ExecuteScalar<long>(
                    "SELECT count FROM main_quests WHERE user_id = ?", userId);
                if (dbCount != grantAmount)
                {
                    throw new Exception($"main_quests.count expected {grantAmount}, got {dbCount}");
                }
            }
        }

        // Receiving an already-RewardReceived mail rejects MailAlreadyReceived.
        private static async UniTask TestReceiveAlreadyReceivedRejects()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalMailBackend mail, long userId) =
                await NewBackendWithSave();

            const long mailId = 102;
            await SeedMail(userId, mailId, cmsMailNo, (int)EMailState.RewardReceived, 0,
                Attachment(stackItemNo, 2));

            await DrainAndReload(backend, bus, mail);

            EErrorCode? code = null;
            NetworkResponse<MailReceive> res = await mail.ReceiveAsync(
                (MailId)(ulong)mailId, null, p => code = p.Code);
            AssertReject(res.IsSuccess, code, EErrorCode.MailAlreadyReceived);
        }

        // Receiving an expired mail (non-zero expire_unix_sec in the past) rejects MailExpired.
        private static async UniTask TestReceiveExpiredRejects()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalMailBackend mail, long userId) =
                await NewBackendWithSave();

            const long mailId = 103;
            // expire_unix_sec = 1 (one second after epoch) — guaranteed in the past.
            await SeedMail(userId, mailId, cmsMailNo, (int)EMailState.Unread, 1,
                Attachment(stackItemNo, 2));

            await DrainAndReload(backend, bus, mail);

            EErrorCode? code = null;
            NetworkResponse<MailReceive> res = await mail.ReceiveAsync(
                (MailId)(ulong)mailId, null, p => code = p.Code);
            AssertReject(res.IsSuccess, code, EErrorCode.MailExpired);
        }

        // Receiving a mail with no attachment rejects MailNoAttachment.
        private static async UniTask TestReceiveNoAttachmentRejects()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalMailBackend mail, long userId) =
                await NewBackendWithSave();

            const long mailId = 104;
            await SeedMail(userId, mailId, cmsMailNo, (int)EMailState.Unread, 0, null);

            await DrainAndReload(backend, bus, mail);

            EErrorCode? code = null;
            NetworkResponse<MailReceive> res = await mail.ReceiveAsync(
                (MailId)(ulong)mailId, null, p => code = p.Code);
            AssertReject(res.IsSuccess, code, EErrorCode.MailNoAttachment);
        }

        // Receiving a mail whose reward would breach the item's CMS MaxAmount rejects
        // ItemLimitExceeded and grants NOTHING (the localbackend mirror of go's pre-tx
        // witem.ValidateDiff -> OverflowItems -> CodeItemLimitExceeded). The cap branch fires
        // when owned > max (go cms.CanIncItemAmount), so this seeds the items row ABOVE the cap
        // (max+1) for a finite-capped stack item, then receives a mail granting more of it: the
        // backend must reject before any persist, leaving the items row unchanged at max+1.
        private static async UniTask TestReceiveOverCapRejects()
        {
            // A stack item with a finite, non-huge MaxAmount so seeding max+1 is feasible.
            (int cappedNo, long max) = ResolveCappedStackItem();
            if (cappedNo == 0)
            {
                throw new Exception("no finite-capped stack CMS item available for the cap test");
            }

            // Create the save, seed the items row ABOVE the cap (max+1) BEFORE the items model
            // loads, then build the backend graph so the items model reflects the over-cap row
            // (owned > max triggers the go CanIncItemAmount reject regardless of the grant size).
            // The seed-before-load order is why this test builds its own graph instead of using
            // NewBackendWithSave (which loads the items model immediately at creation).
            (LocalBackendImpl backend, NetworkEventBus bus, LocalMailBackend mail, long userId) =
                await NewBackendWithSeededItem(cappedNo, max + 1);

            const long mailId = 1107;
            await SeedMail(userId, mailId, cmsMailNo, (int)EMailState.Unread, 0,
                Attachment(cappedNo, 1));

            await DrainAndReload(backend, bus, mail);

            long before = await ItemAmountFromDb(backend, userId, cappedNo);

            EErrorCode? code = null;
            NetworkResponse<MailReceive> res = await mail.ReceiveAsync(
                (MailId)(ulong)mailId, null, p => code = p.Code);
            AssertReject(res.IsSuccess, code, EErrorCode.ItemLimitExceeded);

            // Nothing granted: the items row is unchanged (reject is pre-tx, like go).
            long after = await ItemAmountFromDb(backend, userId, cappedNo);
            if (after != before)
            {
                throw new Exception(
                    $"after over-cap reject, items amount={after}, want unchanged {before}");
            }

            // The mail must NOT have flipped to RewardReceived (reject before any state change).
            MailStatus status = await CaptureStatus(bus, mail, () => mail.RefreshStatusAsync());
            Mail m = status.Mails.First(x => (ulong)x.MailId == (ulong)mailId);
            if (m.State == EMailState.RewardReceived)
            {
                throw new Exception("over-cap reject must NOT flip the mail to RewardReceived");
            }
        }

        // ReceiveAll claims every eligible mail and publishes a single combined ItemDiffEvent
        // (summed deltas); both mails end RewardReceived. The New-Game save seeds default
        // mails (Unread, with attachments), so this first DRAINS the defaults with one
        // receive-all, then seeds the two test mails and asserts the SECOND receive-all grants
        // exactly amtA+amtB (the default grants are excluded by measuring `before` after the
        // drain).
        private static async UniTask TestReceiveAllMulti()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalMailBackend mail, long userId) =
                await NewBackendWithSave();

            // Drain the default-seeded mails first so they don't perturb the delta assertion.
            await DrainAndReload(backend, bus, mail);
            await mail.ReceiveAllAsync();

            const long mailA = 105;
            const long mailB = 106;
            const long amtA = 4;
            const long amtB = 6;
            await SeedMail(userId, mailA, cmsMailNo, (int)EMailState.Unread, 0,
                Attachment(stackItemNo, amtA));
            await SeedMail(userId, mailB, cmsMailNo, (int)EMailState.Read, 0,
                Attachment(stackItemNo, amtB));

            // Reload so the model sees the two newly raw-seeded mails.
            await DrainAndReload(backend, bus, mail);

            long before = await ItemAmountFromDb(backend, userId, stackItemNo);

            ItemDiffEvent capturedItemEvent = null;
            Action<ItemDiffEvent> itemHandler = e => capturedItemEvent = e;
            bus.Subscribe(itemHandler);
            MailStatus after;
            try
            {
                after = await CaptureStatus(bus, mail, () => mail.ReceiveAllAsync());
            }
            finally
            {
                bus.Unsubscribe(itemHandler);
            }

            Mail a = after.Mails.First(x => (ulong)x.MailId == (ulong)mailA);
            Mail b = after.Mails.First(x => (ulong)x.MailId == (ulong)mailB);
            if (a.State != EMailState.RewardReceived || b.State != EMailState.RewardReceived)
            {
                throw new Exception(
                    $"after ReceiveAll, states A={a.State} B={b.State}, want both RewardReceived");
            }

            if (capturedItemEvent == null)
            {
                throw new Exception("ReceiveAll did not publish an ItemDiffEvent");
            }
            // Both mails grant the same stack id, so the combined delta is SUMMED to amtA+amtB
            // (go aggregateItemDiff's sum-by-Id — keep-last would wrongly report only amtB).
            Item combined = capturedItemEvent.Items.FirstOrDefault(i => (int)i.No == stackItemNo);
            if (combined == null || (long)combined.Amount != amtA + amtB)
            {
                throw new Exception(
                    $"combined delta amount={((combined == null) ? -1 : (long)combined.Amount)}, " +
                    $"want exactly {amtA + amtB}");
            }

            // The combined grant added amtA+amtB to the one stack row (defaults already drained).
            long afterAmt = await ItemAmountFromDb(backend, userId, stackItemNo);
            if (afterAmt != before + amtA + amtB)
            {
                throw new Exception(
                    $"items table amount={afterAmt}, want before({before})+{amtA}+{amtB}={before + amtA + amtB}");
            }
        }

        // ReceiveAll with nothing eligible returns empty success: a MailReceiveAll ACK with
        // empty ItemDiff, no throw. The New-Game save seeds default eligible mails, so this
        // first DRAINS them with one receive-all, then asserts a SECOND receive-all (now
        // nothing eligible) carries an empty ItemDiff.
        private static async UniTask TestReceiveAllEmpty()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalMailBackend mail, long userId) =
                await NewBackendWithSave();

            await DrainAndReload(backend, bus, mail);
            // Drain any default-seeded eligible mails.
            await mail.ReceiveAllAsync();

            // Now nothing is eligible: the second receive-all must be an empty success.
            NetworkResponse<MailReceiveAll> res = await mail.ReceiveAllAsync();
            if (!res.IsSuccess)
            {
                throw new Exception("empty-eligible ReceiveAll should succeed");
            }
            if (res.Data == null || res.Data.ItemDiff == null || res.Data.ItemDiff.Count != 0)
            {
                throw new Exception("empty-eligible ReceiveAll should carry an empty ItemDiff");
            }
        }

        // Deleting an unreceived (Unread) mail that still carries an attachment rejects
        // MailHasAttachment (the user must receive first).
        private static async UniTask TestDeleteUnreceivedWithAttachmentRejects()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalMailBackend mail, long userId) =
                await NewBackendWithSave();

            const long mailId = 108;
            await SeedMail(userId, mailId, cmsMailNo, (int)EMailState.Unread, 0,
                Attachment(stackItemNo, 2));

            await DrainAndReload(backend, bus, mail);

            EErrorCode? code = null;
            NetworkResponse<MailDelete> res = await mail.DeleteAsync(
                new List<MailId> { (MailId)(ulong)mailId }, null, p => code = p.Code);
            AssertReject(res.IsSuccess, code, EErrorCode.MailHasAttachment);
        }

        // Deleting a mail with no attachment succeeds and the mail disappears from the published
        // status — a delete flips state to Deleted, and ToStatusDtos filters Deleted-state mails
        // (H1, mirroring go wmail.ToProtoMails), so the client observes the mail vanish.
        private static async UniTask TestDeleteReceivableSucceeds()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalMailBackend mail, long userId) =
                await NewBackendWithSave();

            const long mailId = 109;
            await SeedMail(userId, mailId, cmsMailNo, (int)EMailState.Read, 0, null);

            await DrainAndReload(backend, bus, mail);

            MailStatus after = await CaptureStatus(bus, mail, () =>
                mail.DeleteAsync(new List<MailId> { (MailId)(ulong)mailId }));
            // Deleted mails are filtered out of the status (H1), so the deleted mail must be
            // ABSENT from the published list — the client-observable result of a successful delete.
            if (after.Mails.Any(x => (ulong)x.MailId == (ulong)mailId))
            {
                throw new Exception("after Delete, mail still present in status; want filtered out (Deleted)");
            }
        }

        // --- Facility/crew attachment receive bodies (L-6, L-7) ---

        // L-6: a mail carrying a FACILITY-type attachment. Receive routes it through the L1 router
        // into the facilities table (a minted facility_id), publishes one L2C.FacilityBuy (the
        // localbackend bridge), creates ZERO items rows for the facility item_no, and flips the mail to
        // RewardReceived.
        private static async UniTask TestReceiveFacilityAttachment()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalMailBackend mail, long userId) =
                await NewBackendWithSave();

            int facilityNo = CmsManager.GetItem(facilityItemNo).FacilityNoRows[0].No;

            const long mailId = 140;
            await SeedMail(userId, mailId, cmsMailNo, (int)EMailState.Unread, 0,
                Attachment(facilityItemNo, 1));
            await DrainAndReload(backend, bus, mail);

            FacilityBuy capturedBuy = null;
            Action<FacilityBuy> handler = b => capturedBuy = b;
            bus.Subscribe(handler);
            MailStatus after;
            try
            {
                after = await CaptureStatus(bus, mail, () => mail.ReceiveAsync((MailId)(ulong)mailId));
            }
            finally
            {
                bus.Unsubscribe(handler);
            }

            Mail m = after.Mails.First(x => (ulong)x.MailId == (ulong)mailId);
            if (m.State != EMailState.RewardReceived)
            {
                throw new Exception($"after facility receive, state={m.State}, want RewardReceived");
            }
            if (capturedBuy == null || capturedBuy.Facility == null)
            {
                throw new Exception("facility-attachment receive did not publish a FacilityBuy event");
            }
            if ((int)capturedBuy.Facility.No != facilityNo)
            {
                throw new Exception(
                    $"FacilityBuy.Facility.No={(int)capturedBuy.Facility.No}, want {facilityNo}");
            }

            int facilityRows = await FacilityRowCountFromDb(userId, facilityNo);
            if (facilityRows != 1)
            {
                throw new Exception($"facilities rows for facility_no {facilityNo}: {facilityRows}, want 1");
            }
            int itemRows = await ItemRowCountFromDb(userId, facilityItemNo);
            if (itemRows != 0)
            {
                throw new Exception(
                    $"facility-attachment receive created {itemRows} items rows, want 0");
            }
        }

        // L-6: a mail carrying a CREW-type attachment. Receive routes it into the crews table,
        // publishes one L2C.CrewHire (NOT CrewStatus), creates ZERO items rows, flips to
        // RewardReceived.
        private static async UniTask TestReceiveCrewAttachment()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalMailBackend mail, long userId) =
                await NewBackendWithSave();

            const long mailId = 141;
            await SeedMail(userId, mailId, cmsMailNo, (int)EMailState.Unread, 0,
                Attachment(crewItemNo, 1));
            await DrainAndReload(backend, bus, mail);

            CrewHire capturedHire = null;
            CrewStatus capturedStatus = null;
            Action<CrewHire> hireHandler = h => capturedHire = h;
            Action<CrewStatus> statusHandler = s => capturedStatus = s;
            bus.Subscribe(hireHandler);
            bus.Subscribe(statusHandler);
            MailStatus after;
            try
            {
                after = await CaptureStatus(bus, mail, () => mail.ReceiveAsync((MailId)(ulong)mailId));
            }
            finally
            {
                bus.Unsubscribe(hireHandler);
                bus.Unsubscribe(statusHandler);
            }

            Mail m = after.Mails.First(x => (ulong)x.MailId == (ulong)mailId);
            if (m.State != EMailState.RewardReceived)
            {
                throw new Exception($"after crew receive, state={m.State}, want RewardReceived");
            }
            if (capturedHire == null || capturedHire.Crew == null)
            {
                throw new Exception("crew-attachment receive did not publish a CrewHire event");
            }
            // The CaptureStatus trailing RefreshStatusAsync republishes MailStatus, NOT CrewStatus;
            // the receive itself must never publish a CrewStatus for a grant (full-replace wipe).
            if (capturedStatus != null)
            {
                throw new Exception(
                    "crew-attachment receive published CrewStatus — must be CrewHire only");
            }
            if ((int)capturedHire.Crew.No != crewGrantNo)
            {
                throw new Exception(
                    $"CrewHire.Crew.No={(int)capturedHire.Crew.No}, want {crewGrantNo}");
            }

            int crewRows = await CrewRowCountFromDb(userId, crewGrantNo);
            if (crewRows != 1)
            {
                throw new Exception($"crews rows for crew_no {crewGrantNo}: {crewRows}, want 1");
            }
            int itemRows = await ItemRowCountFromDb(userId, crewItemNo);
            if (itemRows != 0)
            {
                throw new Exception($"crew-attachment receive created {itemRows} items rows, want 0");
            }
        }

        // L-7: receiveAll over a mix of a goods mail, a facility mail, and a crew mail. Each lands
        // in its correct table (items / facilities / crews), a FacilityBuy and a CrewHire are both
        // published (the per-mail post-commit publish), and every mail ends RewardReceived. The
        // New-Game save seeds default eligible mails, so this first drains them, then seeds the
        // three test mails.
        private static async UniTask TestReceiveAllMixedFacilityCrew()
        {
            (LocalBackendImpl backend, NetworkEventBus bus, LocalMailBackend mail, long userId) =
                await NewBackendWithSave();

            // Drain the default-seeded mails so they don't perturb the assertions.
            await DrainAndReload(backend, bus, mail);
            await mail.ReceiveAllAsync();

            int facilityNo = CmsManager.GetItem(facilityItemNo).FacilityNoRows[0].No;
            const long goodsMail = 150;
            const long facilityMail = 151;
            const long crewMail = 152;
            const long goodsAmount = 5;
            await SeedMail(userId, goodsMail, cmsMailNo, (int)EMailState.Unread, 0,
                Attachment(stackItemNo, goodsAmount));
            await SeedMail(userId, facilityMail, cmsMailNo, (int)EMailState.Unread, 0,
                Attachment(facilityItemNo, 1));
            await SeedMail(userId, crewMail, cmsMailNo, (int)EMailState.Unread, 0,
                Attachment(crewItemNo, 1));
            await DrainAndReload(backend, bus, mail);

            long goodsBefore = await ItemAmountFromDb(backend, userId, stackItemNo);

            var buys = new List<FacilityBuy>();
            var hires = new List<CrewHire>();
            Action<FacilityBuy> buyHandler = b => buys.Add(b);
            Action<CrewHire> hireHandler = h => hires.Add(h);
            bus.Subscribe(buyHandler);
            bus.Subscribe(hireHandler);
            MailStatus after;
            try
            {
                after = await CaptureStatus(bus, mail, () => mail.ReceiveAllAsync());
            }
            finally
            {
                bus.Unsubscribe(buyHandler);
                bus.Unsubscribe(hireHandler);
            }

            // All three mails ended RewardReceived.
            foreach (long id in new[] { goodsMail, facilityMail, crewMail })
            {
                Mail m = after.Mails.First(x => (ulong)x.MailId == (ulong)id);
                if (m.State != EMailState.RewardReceived)
                {
                    throw new Exception($"after receiveAll, mail {id} state={m.State}, want RewardReceived");
                }
            }

            // The facility + crew grants each fired exactly one event.
            if (buys.Count != 1)
            {
                throw new Exception($"receiveAll FacilityBuy events={buys.Count}, want 1");
            }
            if (hires.Count != 1)
            {
                throw new Exception($"receiveAll CrewHire events={hires.Count}, want 1");
            }
            if ((int)hires[0].Crew.No != crewGrantNo)
            {
                throw new Exception($"CrewHire.Crew.No={(int)hires[0].Crew.No}, want {crewGrantNo}");
            }

            // Each landed in its correct table.
            long goodsAfter = await ItemAmountFromDb(backend, userId, stackItemNo);
            if (goodsAfter != goodsBefore + goodsAmount)
            {
                throw new Exception(
                    $"goods items amount={goodsAfter}, want before({goodsBefore})+{goodsAmount}");
            }
            int facilityRows = await FacilityRowCountFromDb(userId, facilityNo);
            if (facilityRows != 1)
            {
                throw new Exception($"facilities rows for facility_no {facilityNo}: {facilityRows}, want 1");
            }
            int crewRows = await CrewRowCountFromDb(userId, crewGrantNo);
            if (crewRows != 1)
            {
                throw new Exception($"crews rows for crew_no {crewGrantNo}: {crewRows}, want 1");
            }
            // The facility/crew item_nos never leaked into items.
            if (await ItemRowCountFromDb(userId, facilityItemNo) != 0 ||
                await ItemRowCountFromDb(userId, crewItemNo) != 0)
            {
                throw new Exception("receiveAll leaked a facility/crew item into the items table");
            }
        }

        // --- Harness helpers ---

        // Creates a fresh real LocalBackend with a New-Game save (active context set), plus a
        // real LocalMailBackend over the shared LocalItemModel + LocalItemDatabase. Returns the
        // pieces every test drives.
        private static async UniTask<(LocalBackendImpl, NetworkEventBus, LocalMailBackend, long)>
            NewBackendWithSave()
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

            var bus = new NetworkEventBus();
            var itemModel = new LocalItemModel();
            var itemDb = new LocalItemDatabase(backend);
            // The same LocalItemModel must be loaded so the grant ApplyGrant has the live items
            // model; load it from the just-seeded save.
            List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
            itemModel.LoadFrom(itemRows);

            var trackModel = new LocalTrackModel();
            var trackCms = new CmsProvider();
            var trackDb = new LocalTrackDatabase(backend, itemDb);
            var trackFacilityModel = new LocalFacilityModel();
            var trackFleetModel = new LocalFleetModel();
            var trackCrewModel = new LocalCrewModel();
            var trackBackend = new LocalTrackBackend(backend, bus,
                trackDb,
                trackCms, trackModel, itemModel,
                trackFacilityModel,
                new LocalItemWorld(itemModel, new CmsProvider()),
                new LocalTrackWorld(backend, trackDb, trackCms, trackModel, itemModel,
                    trackFacilityModel, trackFleetModel, trackCrewModel, new LocalUserModel()));
            var mailModel = new LocalMailModel();
            var mail = new LocalMailBackend(
                backend, bus, new LocalMailDatabase(backend, itemDb),
                new CmsProvider(), mailModel, new LocalFacilityModel(), new LocalCrewModel(),
                trackBackend,
                new LocalItemWorld(itemModel, new CmsProvider()),
                new LocalMailWorld(mailModel, new CmsProvider()));
            return (backend, bus, mail, userId);
        }

        // Like NewBackendWithSave, but raw-seeds the items table to `amount` for `itemNo` AFTER
        // the New-Game save commits but BEFORE the shared items model loads — so the loaded
        // items model reflects the seeded amount (the cap test needs owned > max in the model
        // the backend validates against). Returns the same pieces every test drives.
        private static async UniTask<(LocalBackendImpl, NetworkEventBus, LocalMailBackend, long)>
            NewBackendWithSeededItem(int itemNo, long amount)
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

            // Seed the over-cap row BEFORE the items model loads.
            await SeedItemAmount(userId, itemNo, amount);

            var bus = new NetworkEventBus();
            var itemModel = new LocalItemModel();
            var itemDb = new LocalItemDatabase(backend);
            List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
            itemModel.LoadFrom(itemRows);

            var trackModel = new LocalTrackModel();
            var trackCms = new CmsProvider();
            var trackDb = new LocalTrackDatabase(backend, itemDb);
            var trackFacilityModel = new LocalFacilityModel();
            var trackFleetModel = new LocalFleetModel();
            var trackCrewModel = new LocalCrewModel();
            var trackBackend = new LocalTrackBackend(backend, bus,
                trackDb,
                trackCms, trackModel, itemModel,
                trackFacilityModel,
                new LocalItemWorld(itemModel, new CmsProvider()),
                new LocalTrackWorld(backend, trackDb, trackCms, trackModel, itemModel,
                    trackFacilityModel, trackFleetModel, trackCrewModel, new LocalUserModel()));
            var mailModel = new LocalMailModel();
            var mail = new LocalMailBackend(
                backend, bus, new LocalMailDatabase(backend, itemDb),
                new CmsProvider(), mailModel, new LocalFacilityModel(), new LocalCrewModel(),
                trackBackend,
                new LocalItemWorld(itemModel, new CmsProvider()),
                new LocalMailWorld(mailModel, new CmsProvider()));
            return (backend, bus, mail, userId);
        }

        // Drains the async pool (the New-Game writes + raw seed are fire-and-forget on the
        // shared pool — a bare reset mid-write crashes the editor) then runs the backend's
        // initial load so the in-memory model is populated for the mutation.
        private static async UniTask DrainAndReload(
            LocalBackendImpl backend, NetworkEventBus bus, LocalMailBackend mail)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            await mail.LoadAndPublishAsync();
        }

        // Subscribes a one-shot MailStatus handler, runs the mutation, and returns the
        // republished MailStatus (the backend re-loads + publishes after each mutation, the
        // online re-fetch flow). The mutation's own publish of the ACK does not carry the
        // status — the backend re-publishes MailStatus via the load, captured here.
        // Runs a mutation, then captures the post-mutation MailStatus by calling the backend's
        // RefreshStatusAsync — the EXACT online flow (the mutation publishes its ACK, MailStore
        // re-fetches via RefreshStatusAsync). The mutation publishes only the ACK + (for
        // receive) the ItemDiffEvent, never a MailStatus; the trailing RefreshStatusAsync is
        // what republishes the authoritative mail snapshot, captured here.
        private static async UniTask<MailStatus> CaptureStatus<T>(
            NetworkEventBus bus, LocalMailBackend mail, Func<UniTask<NetworkResponse<T>>> mutation)
        {
            await mutation();

            MailStatus captured = null;
            Action<MailStatus> handler = s => captured = s;
            bus.Subscribe(handler);
            try
            {
                await mail.RefreshStatusAsync();
            }
            finally
            {
                bus.Unsubscribe(handler);
            }

            if (captured == null)
            {
                throw new Exception("RefreshStatusAsync published no MailStatus");
            }
            return captured;
        }

        // Reads a stack item's current amount directly from the items table (raw keyed
        // connection), so the grant assertion checks the persisted post-state.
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

        // Resolves a real stack-type (non-unique, belongs-in-items) CMS item_no for seeded
        // attachments. Returns 0 when none is available.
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

        // Resolves a stack-type CMS item with a FINITE, modest MaxAmount (0 < max < 1e9) so the
        // cap test can seed `max+1` without an absurd row. Returns (item_no, max), or (0, 0) when
        // none exists. Excludes unique types (they don't fold into a single amount row) and the
        // uncapped huge-MaxAmount currencies (Gold etc., MaxAmount ~9e17 in the CMS table).
        private static (int, long) ResolveCappedStackItem()
        {
            foreach (CmsItemRow ir in CmsManager.GetAllItemRows())
            {
                if (ir == null || ir.IsInvalid())
                {
                    continue;
                }
                if (!ItemTypeEx.BelongsInItemsTable(ir.ItemType) || ItemTypeEx.IsUniqueType(ir.ItemType))
                {
                    continue;
                }
                if (ir.MaxAmount > 0 && ir.MaxAmount < 1_000_000_000L)
                {
                    return (ir.No, ir.MaxAmount);
                }
            }
            return (0, 0);
        }

        // Resolves a real facility-type CMS item_no whose row maps to ≥1 FacilityNo. Returns 0
        // when none (FC-1 loud gate). Mirrors the go findFacilityTypeItem.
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

        // Resolves a real crew-type CMS item_no whose row maps to ≥1 CrewNo AND is NOT a New-Game
        // default-seeded crew (a seeded crew is already owned → InsertCrewForGrant is a no-op, no
        // CrewHire). Returns the (item_no, crew_no) pair, or (0, 0) when none.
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

        // Counts facilities rows for a facility_no via a raw keyed connection (the L-6/L-7
        // facility-attachment assertion). DrainAndResetPoolAsync before/after (the receive ran a
        // tx + BackupVerifiedAsync — the editor-crash guard).
        private static async UniTask<int> FacilityRowCountFromDb(long userId, int facilityNo)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            int count;
            using (var raw = OpenRaw())
            {
                count = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM facilities WHERE user_id = ? AND facility_no = ?",
                    userId, facilityNo);
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            return count;
        }

        // Counts crews rows for a crew_no via a raw keyed connection.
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

        // Counts items rows for an item_no via a raw keyed connection (the "0 items rows" guard
        // for a facility/crew attachment grant — the router must never write it into items).
        private static async UniTask<int> ItemRowCountFromDb(long userId, int itemNo)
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

        // Raw-seeds the items table so the given item_no holds exactly `amount` in ONE row:
        // deletes any existing rows for that item_no (preserving the one-row-per-stack invariant)
        // then inserts a single row. White-box helper for the cap test (DrainAndResetPoolAsync
        // before/after, the editor-crash guard).
        private static async UniTask SeedItemAmount(long userId, int itemNo, long amount)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                raw.Execute(
                    "DELETE FROM items WHERE user_id = ? AND item_no = ?", userId, itemNo);
                // item_id must be unique per (user_id, item_id); use a high id unlikely to
                // collide with the minted defaults (MAX(id)+1 minting starts low).
                raw.Execute(
                    "INSERT INTO items (user_id, item_id, item_no, amount, lv, opt) " +
                    "VALUES (?, ?, ?, ?, 0, '{}')",
                    userId, 900000L, itemNo, amount);
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
        }

        // Builds an attachment JSON array string for one item reward, or null for no attachment.
        private static string Attachment(int itemNo, long amount)
        {
            return $"[{{\"No\":{itemNo},\"Amount\":{amount}}}]";
        }

        // Raw-seeds one mail row (DrainAndResetPoolAsync before/after, the editor-crash guard).
        private static async UniTask SeedMail(
            long userId, long mailId, int cmsId, int state, long expireUnixSec, string attachment)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                raw.Execute(
                    "INSERT INTO mails (user_id, mail_id, cms_id, state, created_unix_sec, expire_unix_sec, " +
                    "attachment) VALUES (?, ?, ?, ?, ?, ?, ?)",
                    userId, mailId, cmsId, state, 1700000000L, expireUnixSec, attachment);
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
        }

        // Opens our OWN raw connection to the test DB (white-box seeding/inspection).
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
