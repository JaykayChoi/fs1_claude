#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Backend.Local;
using FS1.Backend.Local.World;
using FS1.Network;
using FS1.Backend;
using FS1.Network.Core;
using FS1.Network.L2C;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
// `LocalBackend` is both a namespace (FS1.Backend.Local) and a type
// (FS1.Backend.Local.LocalBackend); inside this file the unqualified name binds to
// the namespace, so alias the type to use it unambiguously.
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;
using FS1.Backend.Dto;

namespace FS1.Editor.Diagnostics
{
    // Mail localbackend load — verifies the mails table create and the load path that
    // LocalMailBackend publishes as a MailStatus event. Mirrors RunLocalFleetLoadTests,
    // plus the two things only Mail does: parsing the attachment JSON column (with the
    // SecureLong amount round-trip) and resolving SenderName from CMS at DTO-build time.
    //
    // Subject under test: LocalBackend.EnsureSchemaAsync (mails table) and
    // LocalMailBackend.LoadAndPublishAsync (rows -> model -> MailStatus publish over a real
    // ICmsProvider). These tests construct a REAL LocalBackend keyed to a DEDICATED test
    // SteamID (distinct from every other runner's id) so they never touch a real player's DB
    // or collide with the item/crew/fleet runners' files.
    //
    // White-box note (assembly boundary): LocalBackend.Db is `internal` to Assembly-CSharp
    // with no [InternalsVisibleTo] for this editor assembly, so raw row writes/reads go
    // through our OWN keyed raw SQLite.SQLiteConnection (OpenRaw, mirroring the fleet runner).
    // The load path is verified at its real seam — the published MailStatus event — by
    // running the actual backend.
    //
    // CMS init is REQUIRED (unlike the fleet runner): the mail load resolves SenderName /
    // SenderProfile / Title / Body from the CMS mail row, so Test 2 calls CmsManager.Initialize()
    // first and seeds a row whose cms_id is a REAL CMS mail-no (CmsManager.GetAllMailRows()
    // .First()). Asserting SenderName == that CMS row's SenderName proves resolution actually
    // ran (a non-throw alone would pass vacuously with the empty-string null-guard).
    //
    // The attachment JSON + SecureLong round-trip IS a point of Test 2: the seeded
    // attachment '[{"No":101,"Amount":5}]' is parsed by Newtonsoft into the model, each amount
    // wrapped (SecureLong) on load and unwrapped back to plain in the published StackDropItem,
    // so asserting the published AttachedItems has one entry No=101 Amount=5 confirms the
    // parse + wrap/unwrap is lossless. state=2 seeds RewardReceived and asserts the SecureInt
    // -> EMailState round-trip.
    //
    // Connection ordering (mirrors the fleet runner, with the extra drain Mail needs):
    // Test 2 does a raw WRITE then an async LOAD in the same test. DrainAndResetPoolAsync()
    // runs BEFORE OpenRaw() (a bare reset mid-write crashes the editor); a SECOND
    // DrainAndResetPoolAsync() runs AFTER the raw connection is disposed (quiescing the
    // just-closed raw handle before the async backend re-opens lazily); the SAME backend
    // object is reused for the load — ActiveSaveId survives in memory.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalMailLoad Tests" 또는
    //   unity-cli exec "FS1.Editor.Diagnostics.RunLocalMailLoadTests.RunAllTests();"
    public static class RunLocalMailLoadTests
    {
        // Distinct from the Item/Crew/Fleet runners' TestSteamId so the runners never share a
        // DB file (each id maps to its own LocalBackend_{id}.db).
        private const ulong TestSteamId = 4567890123456789UL;
        private const string ResultKey = "FS1.Test.RunLocalMailLoadTests.Result";

        [MenuItem("FS1/Test/Run LocalMailLoad Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalMailLoad 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // CMS is needed by both the load test (sender resolution) and the seed test
            // (default-mail rows + their CMS attachment). Initialize once up front (editor
            // sync path); Initialize is idempotent so Test 2's own call is harmless.
            CmsManager.Initialize();

            PlayerPrefs.DeleteKey(ResultKey);
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("Schema: CreateNew 후 mails 테이블 존재",
                TestMailsTableCreated, v => passed += v, e => failed += e);

            await Run("Load: backend 가 mail 행을 MailStatus 로 매핑 (attachment JSON + state + CMS sender)",
                TestLoadMapsToMailStatus, v => passed += v, e => failed += e);

            await Run("Seed: New Game 이 기본메일을 CMS 첨부와 함께 시드 + MailStatus 발행",
                TestNewGameSeedsDefaultMail, v => passed += v, e => failed += e);

            await Run("Load: 잘못된 attachment JSON 메일은 격리(throw 없이 빈 AttachedItems 로 로드)",
                TestMalformedAttachmentJsonIsolated, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== LocalMailLoad 테스트 완료: {passed} passed, {failed} failed ===";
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

        // Test 1 — the mails table exists after a CreateNewSaveAsync (which runs
        // EnsureSchemaAsync on open). Raw inspection via our own keyed connection.
        private static async UniTask TestMailsTableCreated()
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

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int tableCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='mails'");
                if (tableCount != 1)
                {
                    throw new Exception($"mails table not found (count={tableCount})");
                }
            }
        }

        // Test 2 — the load path maps a mail row to a MailStatus and publishes it on the bus.
        // Seeds ONE mail via OpenRaw (mail_id=42, cms_id = a real CMS mail-no, state=2
        // RewardReceived, attachment = '[{"No":101,"Amount":5}]'), runs the real
        // LocalMailBackend over a real CmsProvider, and asserts the single published Mail has:
        //   - MailId == 42 (identity round-trip through (MailId)(ulong)),
        //   - State == EMailState.RewardReceived (proves the SecureInt -> enum round-trip),
        //   - AttachedItems == one item No=101 Amount=5 (proves the attachment JSON parse +
        //     the SecureLong amount wrap/unwrap),
        //   - SenderName == the CMS row's SenderName (proves CMS resolution actually ran, not
        //     just "didn't throw").
        //
        // Columns without a default (user_id, mail_id, cms_id, state, created_unix_sec) are all
        // supplied by the raw INSERT; read_unix_sec/expire_unix_sec/set_expiry_on_attachment/
        // body_format_value have table defaults and title/body are left out (nullable). The
        // live schema has no save_version column (Migration #2), so the INSERT omits it.
        private static async UniTask TestLoadMapsToMailStatus()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            // CMS init BEFORE the seed so a real cms_id is available and the loader can
            // resolve the sender. Without it GetAllMailRows() is empty (the seed below throws
            // loudly rather than silently testing a missing-CMS path).
            CmsManager.Initialize();
            List<CmsMailRow> mailRows = CmsManager.GetAllMailRows().ToList();
            if (mailRows.Count == 0)
            {
                throw new Exception(
                    "CmsManager.GetAllMailRows() is empty — CMS not initialized or the mail " +
                    "table has no rows; the sender-resolution assertion cannot be verified");
            }
            CmsMailRow cmsMail = mailRows[0];
            int cmsId = cmsMail.No;
            string expectedSender = cmsMail.SenderName;

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new CmsProvider(), NewSaveDb(backend));

            NewSaveResult result = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }
            // CreateNew sets the active context, so the backend's load will SELECT this save.
            long userId = result.SaveId.Value.Value;

            // The mail we seed and then expect back in the published MailStatus.
            const long mailId = 42;
            const int state = 2; // EMailState.RewardReceived
            const int attachmentNo = 101;
            const long attachmentAmount = 5;
            const long createdUnixSec = 1700000000L; // unix seconds (the *_unix_sec column unit)
            string attachmentJson = "[{\"No\":101,\"Amount\":5}]";

            // Raw-seed the mail row. DrainAndResetPoolAsync() FIRST: the just-completed
            // CreateNew ran fire-and-forget writes (schema + .bak refresh) on the shared
            // async pool, and a bare OpenRaw/reset mid-write crashes the editor.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                raw.Execute(
                    "INSERT INTO mails (user_id, mail_id, cms_id, state, created_unix_sec, " +
                    "attachment) VALUES (?, ?, ?, ?, ?, ?)",
                    userId, mailId, cmsId, state, createdUnixSec, attachmentJson);
            }

            // SECOND drain: the raw connection just closed; quiesce its native handle before
            // the async backend re-opens the shared pool lazily for the load (skipping this
            // races the raw close against the async re-open — the editor-crash path).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            // Run the real backend (reusing the SAME backend — ActiveSaveId survives the reset
            // and backend.Db re-opens lazily) over a REAL CmsProvider, and capture MailStatus.
            var eventBus = new NetworkEventBus();
            MailStatus captured = null;
            Action<MailStatus> handler = s => captured = s;
            eventBus.Subscribe(handler);
            try
            {
                var mailModel = new LocalMailModel();
                var mailBackend = new LocalMailBackend(
                    backend, eventBus,
                    new LocalMailDatabase(backend, new LocalItemDatabase(backend)),
                    new CmsProvider(), mailModel, new LocalFacilityModel(),
                    new LocalCrewModel(),
                    new LocalTrackBackend(backend, eventBus,
                        new LocalTrackDatabase(backend, new LocalItemDatabase(backend)),
                        new CmsProvider(), new LocalTrackModel(), new LocalItemModel(),
                        new LocalFacilityModel(),
                        new LocalItemWorld(new LocalItemModel(), new CmsProvider()),
                        new LocalTrackWorld(backend,
                            new LocalTrackDatabase(backend, new LocalItemDatabase(backend)),
                            new CmsProvider(), new LocalTrackModel(), new LocalItemModel(),
                            new LocalFacilityModel(), new LocalFleetModel(), new LocalCrewModel(),
                            new LocalUserModel())),
                    new LocalItemWorld(new LocalItemModel(), new CmsProvider()),
                    new LocalMailWorld(mailModel, new CmsProvider()));
                await mailBackend.LoadAndPublishAsync();
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (captured == null)
            {
                throw new Exception("backend did not publish a MailStatus");
            }
            if (captured.Mails == null)
            {
                throw new Exception("MailStatus.Mails is null (must be a non-null list)");
            }

            // The New Game also seeds the default mails, so the published set is the defaults
            // PLUS this one extra (mail_id=42). Assert the count accordingly and locate the
            // extra by its unique mail_id (not by index — order is unspecified, and a default
            // mail could share this row's cms_id).
            int defaultMailCount = CmsManager.GetAllDefaultMailRows().Count(d => d.MailNoRow != null);
            if (captured.Mails.Count != defaultMailCount + 1)
            {
                throw new Exception(
                    $"MailStatus.Mails count={captured.Mails.Count}, want {defaultMailCount + 1} " +
                    "(default-seeded mails + 1 extra)");
            }

            Mail m = captured.Mails.FirstOrDefault(x => (ulong)x.MailId == (ulong)mailId);
            if (m == null)
            {
                throw new Exception($"published MailStatus is missing the extra mail mail_id={mailId}");
            }

            // State: seeded 2 -> SecureInt -> (EMailState)(int) -> RewardReceived.
            if (m.State != EMailState.RewardReceived)
            {
                throw new Exception($"Mail.State={m.State}, want RewardReceived");
            }

            // AttachedItems: the JSON array parsed + the SecureLong amount round-tripped.
            if (m.AttachedItems == null)
            {
                throw new Exception("Mail.AttachedItems is null (must be a non-null list)");
            }
            if (m.AttachedItems.Count != 1)
            {
                throw new Exception(
                    $"Mail.AttachedItems count={m.AttachedItems.Count}, want 1 (one attachment)");
            }
            StackDropItem drop = m.AttachedItems[0];
            if ((int)drop.No != attachmentNo)
            {
                throw new Exception($"AttachedItems[0].No={(int)drop.No}, want {attachmentNo}");
            }
            if ((long)drop.Amount != attachmentAmount)
            {
                throw new Exception(
                    $"AttachedItems[0].Amount={(long)drop.Amount}, want {attachmentAmount} " +
                    "(proves the SecureLong attachment-amount round-trip)");
            }

            // Timestamps: plain long copied straight through (no I64Id wrapper).
            if (m.CreatedUnixSec != createdUnixSec)
            {
                throw new Exception($"Mail.CreatedUnixSec={m.CreatedUnixSec}, want {createdUnixSec}");
            }

            // SenderName: resolved from the CMS row (never stored). Asserting it equals the
            // CMS row's SenderName proves resolution ran (not just the non-null null-guard).
            if (m.SenderName != expectedSender)
            {
                throw new Exception(
                    $"Mail.SenderName='{m.SenderName}', want '{expectedSender}' " +
                    "(CMS sender resolution did not run / produced the wrong value)");
            }
            if (m.SenderName == null)
            {
                throw new Exception("Mail.SenderName is null (CMS resolution must yield non-null)");
            }
        }

        // Test 3 — a New Game seeds the default mails (LocalSaveBackend.SeedDefaultMails,
        // mirroring lobbyd giveDefaultMails). The expected mail set is computed FROM CMS
        // (cms_id = CmsDefaultMailRow.MailNoRow.No; expected attachment parsed from that CMS
        // mail row's Attachment string) so the assertion tracks the real data. The current CMS
        // data has one default mail (No=1, MailNo=1) whose CMS attachment is a 2-item array.
        //
        // The CRITICAL property under test: in localbackend the Mail LOAD has NO CMS attachment
        // fallback (LocalMailModel parses the row column only), unlike the server's read path.
        // So the seed MUST materialize the CMS attachment into the row, and the published mail
        // MUST show those attachment items. This asserts (a) the mails table holds the expected
        // cms_ids with state=Unread and a non-null attachment when the CMS mail has one, and
        // (b) LoadAndPublishAsync publishes each mail with the resolved attachment items + the
        // CMS-resolved sender — proving the seed reaches the Store with rewards intact.
        private static async UniTask TestNewGameSeedsDefaultMail()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            // Expected default mails straight from CMS — the mirror of SeedDefaultMails. Keyed
            // by cms_id -> the expected attachment items (parsed from the CMS mail row, the
            // same source the seeder re-serializes). A CMS mail with no/empty attachment maps
            // to an empty list.
            var expectedAttachmentsByCmsId = new Dictionary<int, List<AttachmentJson>>();
            foreach (CmsDefaultMailRow d in CmsManager.GetAllDefaultMailRows())
            {
                if (d.MailNoRow == null)
                {
                    continue;
                }
                expectedAttachmentsByCmsId[d.MailNoRow.No] = ParseAttachment(d.MailNoRow.Attachment);
            }
            if (expectedAttachmentsByCmsId.Count == 0)
            {
                throw new Exception(
                    "CMS default-mail table is empty (or no rows resolve a CMS mail) — the " +
                    "New-Game mail seed assertion would pass vacuously; expected >= 1 default mail");
            }

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new CmsProvider(), NewSaveDb(backend));

            NewSaveResult result = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }
            long userId = result.SaveId.Value.Value;

            // (a) Raw-assert the seeded mail rows: one per expected cms_id, state=Unread, and a
            // non-null attachment column iff the CMS mail carries attachment items. Drain first.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int seededCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM mails WHERE user_id = ?", userId);
                if (seededCount != expectedAttachmentsByCmsId.Count)
                {
                    throw new Exception(
                        $"seeded mail count={seededCount}, want {expectedAttachmentsByCmsId.Count} " +
                        "(CMS default mails)");
                }

                foreach (KeyValuePair<int, List<AttachmentJson>> kv in expectedAttachmentsByCmsId)
                {
                    List<MailSeedRow> rows = raw.Query<MailSeedRow>(
                        "SELECT state, attachment FROM mails WHERE user_id = ? AND cms_id = ?",
                        userId, kv.Key);
                    if (rows.Count != 1)
                    {
                        throw new Exception($"cms_id {kv.Key}: mail row count={rows.Count}, want 1");
                    }
                    MailSeedRow r = rows[0];
                    if (r.State != (int)EMailState.Unread)
                    {
                        throw new Exception(
                            $"cms_id {kv.Key}: state={r.State}, want Unread ({(int)EMailState.Unread})");
                    }
                    bool expectAttachment = kv.Value.Count > 0;
                    bool hasAttachment = !string.IsNullOrEmpty(r.Attachment);
                    if (expectAttachment != hasAttachment)
                    {
                        throw new Exception(
                            $"cms_id {kv.Key}: attachment present={hasAttachment}, want {expectAttachment} " +
                            "(CMS attachment must be materialized into the row — localbackend has no CMS fallback)");
                    }
                    if (expectAttachment)
                    {
                        List<AttachmentJson> seeded =
                            JsonConvert.DeserializeObject<List<AttachmentJson>>(r.Attachment)
                            ?? new List<AttachmentJson>();
                        AssertAttachmentsEqual(kv.Value, seeded, $"cms_id {kv.Key} row");
                    }
                }
            }

            // (b) The seeded mails must reach the Store via a published MailStatus with the
            // attachment items resolved. Drain again before the async backend re-opens.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var eventBus = new NetworkEventBus();
            MailStatus captured = null;
            Action<MailStatus> handler = s => captured = s;
            eventBus.Subscribe(handler);
            try
            {
                var mailModel = new LocalMailModel();
                var mailBackend = new LocalMailBackend(
                    backend, eventBus,
                    new LocalMailDatabase(backend, new LocalItemDatabase(backend)),
                    new CmsProvider(), mailModel, new LocalFacilityModel(),
                    new LocalCrewModel(),
                    new LocalTrackBackend(backend, eventBus,
                        new LocalTrackDatabase(backend, new LocalItemDatabase(backend)),
                        new CmsProvider(), new LocalTrackModel(), new LocalItemModel(),
                        new LocalFacilityModel(),
                        new LocalItemWorld(new LocalItemModel(), new CmsProvider()),
                        new LocalTrackWorld(backend,
                            new LocalTrackDatabase(backend, new LocalItemDatabase(backend)),
                            new CmsProvider(), new LocalTrackModel(), new LocalItemModel(),
                            new LocalFacilityModel(), new LocalFleetModel(), new LocalCrewModel(),
                            new LocalUserModel())),
                    new LocalItemWorld(new LocalItemModel(), new CmsProvider()),
                    new LocalMailWorld(mailModel, new CmsProvider()));
                await mailBackend.LoadAndPublishAsync();
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (captured == null || captured.Mails == null)
            {
                throw new Exception("backend did not publish a (non-null) MailStatus after New Game");
            }
            if (captured.Mails.Count != expectedAttachmentsByCmsId.Count)
            {
                throw new Exception(
                    $"published mail count={captured.Mails.Count}, want {expectedAttachmentsByCmsId.Count}");
            }
            foreach (Mail m in captured.Mails)
            {
                int cmsId = (int)m.CmsId;
                if (!expectedAttachmentsByCmsId.TryGetValue(cmsId, out List<AttachmentJson> wantAtt))
                {
                    throw new Exception($"published unexpected mail cms_id={cmsId}");
                }
                if (m.State != EMailState.Unread)
                {
                    throw new Exception($"published mail cms_id={cmsId} State={m.State}, want Unread");
                }
                // The published attachment items must match the CMS attachment — the whole
                // point of materializing it at seed time.
                List<AttachmentJson> publishedAtt = (m.AttachedItems ?? new List<StackDropItem>())
                    .Select(s => new AttachmentJson { No = (int)s.No, Amount = (long)s.Amount })
                    .ToList();
                AssertAttachmentsEqual(wantAtt, publishedAtt, $"cms_id {cmsId} published");

                // Sender resolves from CMS (never stored) — a non-null sender proves resolution.
                CmsMailRow cmsRow = CmsManager.GetMail(cmsId);
                if (cmsRow != null && m.SenderName != cmsRow.SenderName)
                {
                    throw new Exception(
                        $"published mail cms_id={cmsId} SenderName='{m.SenderName}', " +
                        $"want '{cmsRow.SenderName}' (CMS resolution)");
                }
            }
        }

        // Test 4 — a mail whose attachment column holds MALFORMED (non-empty invalid) JSON must
        // NOT abort the whole post-login mail load. JsonConvert.DeserializeObject THROWS on
        // invalid JSON (the `?? new List<>()` only covers a null return from valid-but-empty
        // content), so before the fix one corrupt row would throw out of LoadFrom and drop ALL
        // mail. MailRowMapper now isolates the parse in try/catch: the bad mail loads with empty
        // attachments and every other mail is unaffected. This seeds ONE mail (mail_id=43) with
        // attachment = '{not valid json' (a real cms_id so sender resolution is not the variable
        // under test — only the attachment is malformed) and asserts (a) the load does NOT throw
        // (the Run wrapper would catch a throw and mark this failed) and (b) that mail is present
        // with a non-null, EMPTY AttachedItems list.
        //
        // Drain ordering mirrors Test 2 exactly (the editor-crash hazard, not optional):
        // DrainAndResetPoolAsync() before the raw seed, a SECOND drain after the raw handle is
        // disposed and before the async backend re-opens the shared pool for the load.
        private static async UniTask TestMalformedAttachmentJsonIsolated()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            // Real cms_id so the loader's CMS sender resolution succeeds — the ONLY malformed
            // thing in this row is the attachment column. Without CMS the seed would test a
            // different (missing-CMS) path, so fail loudly if CMS has no mail rows.
            CmsManager.Initialize();
            List<CmsMailRow> mailRows = CmsManager.GetAllMailRows().ToList();
            if (mailRows.Count == 0)
            {
                throw new Exception(
                    "CmsManager.GetAllMailRows() is empty — CMS not initialized or the mail " +
                    "table has no rows; cannot seed a malformed-attachment mail with a real cms_id");
            }
            int cmsId = mailRows[0].No;

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new CmsProvider(), NewSaveDb(backend));

            NewSaveResult result = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }
            long userId = result.SaveId.Value.Value;

            const long mailId = 43;
            const int state = 0; // EMailState.Unread
            const long createdUnixSec = 1700000000L; // unix seconds (the *_unix_sec column unit)
            // Malformed (non-empty invalid) JSON: JsonConvert.DeserializeObject throws on this,
            // which the MapToModel try/catch must isolate (empty attachments, no abort).
            const string badAttachment = "{not valid json";

            // Drain FIRST: CreateNew ran fire-and-forget writes on the shared async pool; a bare
            // OpenRaw/reset mid-write crashes the editor.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                raw.Execute(
                    "INSERT INTO mails (user_id, mail_id, cms_id, state, created_unix_sec, " +
                    "attachment) VALUES (?, ?, ?, ?, ?, ?)",
                    userId, mailId, cmsId, state, createdUnixSec, badAttachment);
            }

            // SECOND drain: quiesce the just-closed raw handle before the async backend re-opens
            // the shared pool lazily for the load.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            // Run the real backend — a throw here propagates out of LoadAndPublishAsync and the
            // Run wrapper records this test as FAILED (which is exactly the regression guard:
            // before the fix, the malformed row threw and aborted the load).
            var eventBus = new NetworkEventBus();
            MailStatus captured = null;
            Action<MailStatus> handler = s => captured = s;
            eventBus.Subscribe(handler);
            try
            {
                var mailModel = new LocalMailModel();
                var mailBackend = new LocalMailBackend(
                    backend, eventBus,
                    new LocalMailDatabase(backend, new LocalItemDatabase(backend)),
                    new CmsProvider(), mailModel, new LocalFacilityModel(),
                    new LocalCrewModel(),
                    new LocalTrackBackend(backend, eventBus,
                        new LocalTrackDatabase(backend, new LocalItemDatabase(backend)),
                        new CmsProvider(), new LocalTrackModel(), new LocalItemModel(),
                        new LocalFacilityModel(),
                        new LocalItemWorld(new LocalItemModel(), new CmsProvider()),
                        new LocalTrackWorld(backend,
                            new LocalTrackDatabase(backend, new LocalItemDatabase(backend)),
                            new CmsProvider(), new LocalTrackModel(), new LocalItemModel(),
                            new LocalFacilityModel(), new LocalFleetModel(), new LocalCrewModel(),
                            new LocalUserModel())),
                    new LocalItemWorld(new LocalItemModel(), new CmsProvider()),
                    new LocalMailWorld(mailModel, new CmsProvider()));
                await mailBackend.LoadAndPublishAsync();
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (captured == null || captured.Mails == null)
            {
                throw new Exception(
                    "backend did not publish a (non-null) MailStatus — the malformed attachment " +
                    "must be isolated, not abort the whole load");
            }

            // The published set is the default-seeded mails PLUS this one extra (mail_id=43).
            int defaultMailCount = CmsManager.GetAllDefaultMailRows().Count(d => d.MailNoRow != null);
            if (captured.Mails.Count != defaultMailCount + 1)
            {
                throw new Exception(
                    $"MailStatus.Mails count={captured.Mails.Count}, want {defaultMailCount + 1} " +
                    "(default-seeded mails + the 1 malformed-attachment mail, which must still load)");
            }

            Mail m = captured.Mails.FirstOrDefault(x => (ulong)x.MailId == (ulong)mailId);
            if (m == null)
            {
                throw new Exception(
                    $"published MailStatus is missing the malformed-attachment mail mail_id={mailId} " +
                    "(it must load with empty attachments, not be dropped)");
            }

            // The whole point: the bad JSON degraded to a non-null EMPTY attachment list.
            if (m.AttachedItems == null)
            {
                throw new Exception("malformed-attachment Mail.AttachedItems is null (must be a non-null list)");
            }
            if (m.AttachedItems.Count != 0)
            {
                throw new Exception(
                    $"malformed-attachment Mail.AttachedItems count={m.AttachedItems.Count}, want 0 " +
                    "(a bad attachment column must drop to empty attachments)");
            }
        }

        // --- Helpers ---

        // Parses a CMS attachment string into the AttachmentJson list, returning an empty list
        // for null/empty/"[]"/"null"/unparseable — the SAME normalization SeedDefaultMails uses
        // to decide whether a mail carries rewards. Keeps the expectation in lockstep with the
        // seeder so a CMS data change moves both together.
        private static List<AttachmentJson> ParseAttachment(string cmsAttachment)
        {
            if (string.IsNullOrEmpty(cmsAttachment) ||
                cmsAttachment == "null" || cmsAttachment == "[]")
            {
                return new List<AttachmentJson>();
            }
            try
            {
                return JsonConvert.DeserializeObject<List<AttachmentJson>>(cmsAttachment)
                    ?? new List<AttachmentJson>();
            }
            catch (JsonException)
            {
                return new List<AttachmentJson>();
            }
        }

        // Asserts two attachment lists carry the same {No, Amount} multiset (order-independent).
        // `where` tags the failure site (row vs published).
        private static void AssertAttachmentsEqual(
            List<AttachmentJson> want, List<AttachmentJson> got, string where)
        {
            if (want.Count != got.Count)
            {
                throw new Exception(
                    $"{where}: attachment count={got.Count}, want {want.Count}");
            }
            var wantByNo = want.ToDictionary(a => a.No, a => a.Amount);
            foreach (AttachmentJson a in got)
            {
                if (!wantByNo.TryGetValue(a.No, out long amount) || amount != a.Amount)
                {
                    throw new Exception(
                        $"{where}: attachment No={a.No} Amount={a.Amount} not in expected set");
                }
            }
        }

        // Row POCO for the raw mail-seed read in Test 3. sqlite-net maps the columns onto these
        // settable properties (the production MailRow lives in Assembly-CSharp and is not
        // reachable from this editor assembly).
        private sealed class MailSeedRow
        {
            [SQLite.Column("state")]
            public int State { get; set; }

            [SQLite.Column("attachment")]
            public string Attachment { get; set; }
        }

        // Opens our OWN raw (synchronous) connection to the test DB for white-box row seeding/inspection;
        // the caller must DrainAndResetPoolAsync() first so the file is unlocked.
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

        // Constructs a real LocalSaveDatabase (the Save domain's DB half) over the test
        // LocalBackend, wired with the 5 domain DBs its New-Game seed composite needs — the
        // same nested graph VContainer builds in production. Routed through one helper so the
        // nested construction is not copy-pasted at every LocalSaveBackend test site.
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
