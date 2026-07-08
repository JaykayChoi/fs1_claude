#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using Newtonsoft.Json;
using SQLite;
using UnityEngine;

namespace FS1.Backend.Local
{
    // DB-query layer for the localbackend `mails` table (the "DB queries" half of the
    // domain's two-class split; LocalMailBackend is the API/business half). The ONLY
    // place that knows the mails SQL + row shape (MailRow / MailRowMapper).
    //
    // The interface lets the domain's business logic be tested against a fake database
    // (no SQLite) — sidestepping the shared static async-pool crash hazard in tests
    // (LOCALBACKEND.md Testing). The concrete impl is SQLite over the shared
    // LocalBackend connection; storage is always SQLite in the localbackend, so the interface is
    // for test-mockability, not runtime swapping. Mirrors ILocalFleetDatabase, with ONLY
    // the raw-row query — LocalMailModel owns the DTO assembly (Mail builds its DTOs from
    // the model + CMS, never a direct DTO query the way Item does).
    public interface ILocalMailDatabase
    {
        // The active save's raw mail rows (no wrapper conversion, no state filter). Empty
        // list when no active save. This is the load entry point for the in-memory
        // authoritative model (LocalMailModel.LoadFrom): the model needs the plain row
        // values to wrap state/amounts in Secure* and resolve sender/title from CMS itself.
        UniTask<List<MailRow>> GetActiveSaveMailRowsAsync();

        // The New-Game starter-mail seed primitive, mirroring the OUTCOME of lobbyd
        // giveDefaultMails (auth/defaults.go) + wmail.CreateMailFromCms. Conn-TAKING: it
        // participates in the CALLER-owned New-Game transaction (LocalSaveDatabase's
        // composite) and NEVER opens its own tx, so the mails INSERTs commit atomically with
        // the save row and every other domain's seed. Synchronous conn.* only. The minted
        // mail_id (MAX+1 per save) is SQL, so it lives here. A malformed CMS attachment string
        // is isolated by a try/catch so it can never abort the whole New-Game tx.
        void SeedDefaults(SQLiteConnection conn, long userId, List<CmsDefaultMailRow> rows, long now);

        // Persists a batch of Unread->Read flips in ONE tx (the localbackend mirror of go
        // wdb.UpdateMailsRead): for each mail_id, UPDATE state=Read + read_unix_sec=now. The backend
        // has already filtered to eligible Unread mails (idempotent skip of already-Read), so
        // this is a pure write. Empty list is a no-op (still opens/commits an empty tx for
        // call symmetry; the backend skips the call when there is nothing to flip). tx-owning.
        UniTask SetMailsReadAsync(long userId, IReadOnlyList<long> mailIds, long readUnixSec);

        // Persists a single mail receive in ONE atomic tx (the localbackend mirror of go
        // wdb.ReceiveMailItems): UPDATE the mail's state=RewardReceived (+ expire_unix_sec when the
        // set_expiry_on_attachment expiry was computed) AND grant the attachment rewards into
        // the items rows in the SAME tx (via itemDb.GrantAttachments on this conn — the
        // deliberate DB->DB edge that keeps the items SQL in the items DB while still being
        // inside the mail tx). Returns the granted items' POST-STATE so the backend can mirror
        // it into the in-memory item model and publish the ItemStatusEvent. `grants` is the
        // per-item_no folded reward totals. tx-owning.
        // `trackUpsert` (null 허용): GetItem 적립의 track 행 upsert 를 이 tx 의 마지막에
        // 함께 기록 (R2 localbackend same-tx 규칙; 락 순서 items < mails < main_quests/play_tracks).
        // `sink` (null 허용): a mail attachment may carry a facility/crew-type item, which the L1
        // ItemType router inside GrantAttachments routes into the facilities/crews table (NOT
        // items) within THIS same mail tx — the minted facility_ids + granted crew_nos land in the
        // sink so the backend can publish L2C.FacilityBuy / L2C.CrewHire + mirror the facility/crew
        // models post-commit. null when the caller does not consume facility/crew grants.
        // `newUserLevel` (null 허용): Part D — when a mail attachment's Exp grant crosses a UserLevel
        // threshold, the caller passes the new level and it is written to users.level IN THIS tx.
        UniTask<List<ItemRow>> SetMailReceivedAsync(
            long userId, long mailId, long? expireUnixSec,
            IReadOnlyDictionary<int, long> grants, ICmsProvider cms,
            TrackUpsertData trackUpsert = null, GrantSideEffects sink = null,
            int? newUserLevel = null);

        // Persists a batch of soft-deletes in ONE tx (the localbackend mirror of go wdb.DeleteMails):
        // for each mail_id, UPDATE state=Deleted. The backend has validated each mail
        // (exists, not already deleted, no unreceived attachment) first. tx-owning.
        UniTask SetMailsDeletedAsync(long userId, IReadOnlyList<long> mailIds);

        // Inserts a single cheat mail as a REAL Unread row (the localbackend mirror of go cheat/mail
        // handleMail + cheat/pendingMail handlePendingMail — both materialize a real mail row
        // in the localbackend). Mints a sequential mail_id (MAX+1 per save), normalizes the cheat-supplied
        // attachment JSON through the same AttachmentJson shape the load reads (so the reward is
        // MATERIALIZED into the row — the localbackend load has no CMS-attachment fallback, so a null
        // here would surface a silently-empty reward), and stores the computed expiry +
        // set_expiry_on_attachment flag. Returns the inserted row so the backend can build the
        // CheatMail ACK and prove the attachment is non-empty. tx-owning.
        UniTask<MailRow> InsertCheatMailAsync(
            long userId, int cmsId, string title, string body, string attachment,
            bool setExpiryOnAttachment, long expireUnixSec);
    }

    public sealed class LocalMailDatabase : ILocalMailDatabase
    {
        private readonly LocalBackend backend;

        // The items DB, injected so the receive tx can grant attachment rewards inside the
        // mail tx while the items SQL stays in the items DB (the deliberate DB->DB edge,
        // mirroring LocalFacilityDatabase's itemDb for Buy). GrantAttachments is the only
        // method called here, and only from inside SetMailReceivedAsync's tx (so it shares
        // that tx's conn; receiveAll calls SetMailReceivedAsync once per mail).
        private readonly ILocalItemDatabase itemDb;

        public LocalMailDatabase(LocalBackend backend, ILocalItemDatabase itemDb)
        {
            this.backend = backend;
            this.itemDb = itemDb;
        }

        public async UniTask<List<MailRow>> GetActiveSaveMailRowsAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return new List<MailRow>();
            }

            // No state filter — load every mail row for the active save (including Read /
            // RewardReceived / Deleted), exactly the rows the model needs to publish the
            // full MailStatus (the client decides what to show; the load mirrors the go server,
            // which returns the whole mailbox).
            return await backend.Db.QueryAsync<MailRow>(
                "SELECT user_id, mail_id, cms_id, state, created_unix_sec, read_unix_sec, expire_unix_sec, " +
                "set_expiry_on_attachment, title, body, body_format_value, attachment " +
                "FROM mails WHERE user_id = ?",
                backend.ActiveSaveId.Value.Value);
        }

        // Seeds the New-Game starter mails into the mails table inside the CALLER's
        // RunInTransactionAsync lambda (LocalSaveDatabase's New-Game composite), so it uses
        // only synchronous conn.* calls and never opens its own tx — the whole starter state
        // commits atomically.
        //
        // Column mapping (mirrors genv.FMail built by CreateMailFromCms):
        //   - mail_id: a minted sequential instance id (MAX+1 per save, like the items /
        //     facilities minters). The go server uses a sqflake id; the localbackend uses a deterministic
        //     per-save counter (PK is (user_id, mail_id)).
        //   - cms_id: row.MailNo — the CMS mail TYPE (the go server's mailRow.No). NOT row.No
        //     (the default-row identity).
        //   - state: Unread (the go server's cms.MailStateUnread).
        //   - created_unix_sec: `now` (the New-Game create wall-clock, threaded in), mirroring the
        //     go server's timeop.UnixSecNow() in CreateMail. A display timestamp (not cheat-relevant);
        //     stamping the create time keeps a freshly-seeded starter mail from showing epoch-0
        //     (1970). read_unix_sec / expire_unix_sec: 0 (unread, no expiry computed in the localbackend).
        //   - set_expiry_on_attachment: 0 (CreateMailFromCms passes setExpiryOnAttach=false).
        //   - title / body: NULL — the go server leaves them empty and the load resolves them
        //     from CMS (LocalMailModel.ResolveTitle/ResolveBody fall back to cms.GetMail).
        //     body_format_value: 0.
        //   - attachment: the CMS-resolved attachment JSON, re-serialized through the SAME
        //     AttachmentJson POCO the Mail LOAD reads. The go server stores NULL here and its
        //     READ path falls back to cms.Mail[cmsId].Attachment (wmail.rawAttachment), but
        //     the localbackend Mail load has NO CMS attachment fallback (LocalMailModel parses the
        //     row column only), so the attachment MUST be materialized into the row now or
        //     localbackend mail would show no rewards. A CMS row with no attachment (or one that
        //     parses to empty) stores NULL.
        public void SeedDefaults(SQLiteConnection conn, long userId, List<CmsDefaultMailRow> rows, long now)
        {
            long nextMailId = conn.ExecuteScalar<long>(
                "SELECT IFNULL(MAX(mail_id), 0) + 1 FROM mails WHERE user_id = ?", userId);

            foreach (CmsDefaultMailRow d in rows)
            {
                if (d.MailNoRow == null)
                {
                    // Mirror the go server's skip of an unresolved default-mail row
                    // (defaults.go:179-181). A missing CMS mail row means there is no
                    // cms_id / attachment to seed.
                    continue;
                }

                // Resolve the CMS attachment string into the row's attachment JSON. The CMS
                // value is a string-quoted array ([{"No":"1","Amount":"100000"}, ...]);
                // re-serializing through AttachmentJson yields the numeric shape the load's
                // JsonConvert.DeserializeObject<List<AttachmentJson>> reads. An absent /
                // empty / "[]" / "null" attachment stores SQL NULL (a mail with no rewards).
                string attachmentJson = BuildAttachmentJson(d.MailNoRow.Attachment);

                conn.Execute(
                    "INSERT INTO mails " +
                    "(user_id, mail_id, cms_id, state, created_unix_sec, read_unix_sec, expire_unix_sec, " +
                    "set_expiry_on_attachment, title, body, body_format_value, attachment) " +
                    "VALUES (?, ?, ?, ?, ?, 0, 0, 0, NULL, NULL, 0, ?)",
                    userId,
                    nextMailId++,
                    d.MailNoRow.No,
                    (int)EMailState.Unread,
                    now,
                    attachmentJson);
            }
        }

        // Persists a batch of Unread->Read flips inside a DB-owned tx (mirrors go
        // wdb.UpdateMailsRead). One UPDATE per mail_id (state=Read, read_unix_sec=now); the WHERE
        // also guards state=Unread so a concurrent flip can't double-apply, matching the
        // backend's eligible-Unread filter. A DB error throws and the backend's catch rejects
        // (model untouched, mutate-after-commit).
        public async UniTask SetMailsReadAsync(
            long userId, IReadOnlyList<long> mailIds, long readUnixSec)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                foreach (long mailId in mailIds)
                {
                    conn.Execute(
                        "UPDATE mails SET state = ?, read_unix_sec = ? " +
                        "WHERE user_id = ? AND mail_id = ? AND state = ?",
                        (int)EMailState.Read, readUnixSec, userId, mailId, (int)EMailState.Unread);
                }
            });
        }

        // Persists a single mail receive in ONE atomic tx (mirrors go wdb.ReceiveMailItems):
        // grant the attachment rewards into the items rows (itemDb.GrantAttachments on THIS
        // conn — the DB->DB edge, so the grant is inside this tx), then flip the mail to
        // RewardReceived (+ expire_unix_sec when computed). Returns the granted items' post-state
        // (captured in a closure var, the LocalFacilityDatabase.SaveBuyAsync pattern). The
        // grant runs BEFORE the mail flip so the lock order is items -> mails (GO_RULE.md).
        public async UniTask<List<ItemRow>> SetMailReceivedAsync(
            long userId, long mailId, long? expireUnixSec,
            IReadOnlyDictionary<int, long> grants, ICmsProvider cms,
            TrackUpsertData trackUpsert = null, GrantSideEffects sink = null,
            int? newUserLevel = null)
        {
            List<ItemRow> granted = null;
            await backend.Db.RunInTransactionAsync(conn =>
            {
                granted = itemDb.GrantAttachments(conn, userId, grants, cms, sink);
                // Write expire_unix_sec ONLY for a set_expiry mail (expireUnixSec has a value); a non-set_expiry
                // mail leaves the column UNTOUCHED, mirroring go ApplyReceive's `if !expireTime.IsZero()`
                // (B2). The state flip to RewardReceived always runs.
                //
                // State-guarded flip ((Unread|Read) -> RewardReceived ONLY) — the shape mirror of the
                // go server's guarded updateMailReceivedBatch (there the guard backstops the dup-login
                // two-session race). Single-player has no second session and the backend already
                // validated the state from its in-memory model under the mutation lock, so a 0-row
                // match here can only mean model != DB — an invariant breach. Throw to abort the tx
                // (the items grant + track upsert roll back) rather than double-grant against a
                // diverged row; the backend's tx-throw path surfaces it as InvalidState.
                int flipped;
                if (expireUnixSec.HasValue)
                {
                    flipped = conn.Execute(
                        "UPDATE mails SET state = ?, expire_unix_sec = ? " +
                        "WHERE user_id = ? AND mail_id = ? AND state IN (?, ?)",
                        (int)EMailState.RewardReceived, expireUnixSec.Value, userId, mailId,
                        (int)EMailState.Unread, (int)EMailState.Read);
                }
                else
                {
                    flipped = conn.Execute(
                        "UPDATE mails SET state = ? " +
                        "WHERE user_id = ? AND mail_id = ? AND state IN (?, ?)",
                        (int)EMailState.RewardReceived, userId, mailId,
                        (int)EMailState.Unread, (int)EMailState.Read);
                }
                if (flipped != 1)
                {
                    throw new System.InvalidOperationException(
                        $"mail receive state guard: mail {mailId} is not in a receivable state.");
                }
                // GetItem 적립의 track upsert — 같은 tx 의 마지막 (락 순서:
                // items < mails < main_quests/play_tracks). null 이면 no-op.
                LocalTrackDatabase.UpsertInTransaction(conn, userId, trackUpsert);
                // Part D — users.level write-only shadow (no-op when null).
                LocalUserLevel.WriteInTransaction(conn, userId, newUserLevel);
            });
            return granted;
        }

        // Persists a batch of soft-deletes inside a DB-owned tx (mirrors go wdb.DeleteMails):
        // one UPDATE per mail_id setting state=Deleted (the row is kept — the localbackend soft
        // delete, exactly like the go server). The backend has validated each mail first.
        public async UniTask SetMailsDeletedAsync(long userId, IReadOnlyList<long> mailIds)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                foreach (long mailId in mailIds)
                {
                    conn.Execute(
                        "UPDATE mails SET state = ? WHERE user_id = ? AND mail_id = ?",
                        (int)EMailState.Deleted, userId, mailId);
                }
            });
        }

        // Inserts a single cheat mail as a real Unread row in this DB's OWN tx (mirrors go
        // cheat/mail + cheat/pendingMail, both materialized in the localbackend). Mints mail_id = MAX+1,
        // normalizes the cheat attachment JSON through BuildAttachmentJson (so the reward is
        // materialized into the attachment column — the localbackend load has no CMS fallback), stamps
        // created_unix_sec = now, and stores the computed expiry + flag. Returns the inserted MailRow
        // (post-state) so the backend builds the CheatMail ACK and proves a non-empty attachment.
        public async UniTask<MailRow> InsertCheatMailAsync(
            long userId, int cmsId, string title, string body, string attachment,
            bool setExpiryOnAttachment, long expireUnixSec)
        {
            // created_unix_sec: unix seconds now (the mails *_unix_sec unit — matches go's
            // timeop.UnixSecNow()). Computed here so the row and the returned post-state agree.
            long createdUnixSec = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            // Materialize the attachment: normalize the cheat-supplied JSON through the same
            // AttachmentJson shape the load reads, so the row stores numeric [{No,Amount}] and
            // the localbackend load surfaces a non-empty reward (or SQL NULL when there is none).
            string attachmentJson = BuildAttachmentJson(attachment);

            // title / body: store the cheat value only when non-empty; otherwise NULL so the load
            // falls back to the CMS template (LocalMailModel.ResolveTitle/ResolveBody).
            string titleCol = string.IsNullOrEmpty(title) ? null : title;
            string bodyCol = string.IsNullOrEmpty(body) ? null : body;
            int setExpiryFlag = setExpiryOnAttachment ? 1 : 0;

            long mailId = 0;
            await backend.Db.RunInTransactionAsync(conn =>
            {
                mailId = conn.ExecuteScalar<long>(
                    "SELECT IFNULL(MAX(mail_id), 0) + 1 FROM mails WHERE user_id = ?", userId);
                conn.Execute(
                    "INSERT INTO mails " +
                    "(user_id, mail_id, cms_id, state, created_unix_sec, read_unix_sec, expire_unix_sec, " +
                    "set_expiry_on_attachment, title, body, body_format_value, attachment) " +
                    "VALUES (?, ?, ?, ?, ?, 0, ?, ?, ?, ?, 0, ?)",
                    userId, mailId, cmsId, (int)EMailState.Unread, createdUnixSec, expireUnixSec,
                    setExpiryFlag, titleCol, bodyCol, attachmentJson);
            });

            return new MailRow
            {
                UserId = userId,
                MailId = mailId,
                CmsId = cmsId,
                State = (int)EMailState.Unread,
                CreatedUnixSec = createdUnixSec,
                ReadUnixSec = 0,
                ExpireUnixSec = expireUnixSec,
                SetExpiryOnAttachment = setExpiryFlag,
                Title = titleCol,
                Body = bodyCol,
                BodyFormatValue = 0,
                Attachment = attachmentJson,
            };
        }

        // Conn-TAKING delivery-mail INSERT for a CALLER-owned transaction — the auction buy/cancel
        // rail (the DB→DB edge, like LocalFleetDatabase.InsertShipForBuild): the delivery mail
        // commits atomically with the auctions row move, mirroring the go SaveAuctionBuy/Cancel
        // batches (mails ride the same tx; a lost guard rolls the mail back too). Title/body store
        // NULL so the load falls back to the CMS template (the Mail.xlsx 거래소 rows); expiry comes
        // from the CMS RetensionSec the caller already computed. Mints mail_id = MAX+1 (the
        // localbackend minter convention) and returns it so the caller can build the Mail DTO.
        // Static: the mails SQL stays in this class, no instance plumbing inside the tx lambda.
        public static long InsertMailForDelivery(
            SQLiteConnection conn, long userId, int cmsId, string attachmentJson,
            long createdUnixSec, long expireUnixSec)
        {
            long mailId = conn.ExecuteScalar<long>(
                "SELECT IFNULL(MAX(mail_id), 0) + 1 FROM mails WHERE user_id = ?", userId);
            conn.Execute(
                "INSERT INTO mails " +
                "(user_id, mail_id, cms_id, state, created_unix_sec, read_unix_sec, expire_unix_sec, " +
                "set_expiry_on_attachment, title, body, body_format_value, attachment) " +
                "VALUES (?, ?, ?, ?, ?, 0, ?, 0, NULL, NULL, 0, ?)",
                userId, mailId, cmsId, (int)EMailState.Unread, createdUnixSec, expireUnixSec,
                attachmentJson);
            return mailId;
        }

        // Re-serializes a CMS mail attachment string into the canonical AttachmentJson array
        // the Mail load reads, or returns null when there is nothing to attach. The CMS string
        // carries quoted numbers ("No":"1"); round-tripping through AttachmentJson (int No,
        // long Amount) normalizes it to [{"No":1,"Amount":100000}, ...]. Returns null for an
        // empty / "[]" / "null" / unparseable attachment so the row stores SQL NULL (a mail
        // with no rewards), matching how the load treats a null/empty column.
        private static string BuildAttachmentJson(string cmsAttachment)
        {
            if (string.IsNullOrEmpty(cmsAttachment) ||
                cmsAttachment == "null" || cmsAttachment == "[]")
            {
                return null;
            }

            List<AttachmentJson> parsed;
            try
            {
                parsed = JsonConvert.DeserializeObject<List<AttachmentJson>>(cmsAttachment);
            }
            catch (JsonException e)
            {
                // A malformed CMS attachment string must not abort the whole New-Game tx —
                // log and seed the mail with no attachment (the mail itself is still useful).
                Debug.LogWarning(
                    $"[NewSaveSeed] default mail attachment JSON could not be parsed " +
                    $"('{cmsAttachment}': {e.Message}); seeding the mail with no attachment.");
                return null;
            }

            if (parsed == null || parsed.Count == 0)
            {
                return null;
            }

            return JsonConvert.SerializeObject(parsed);
        }
    }
}
#endif
