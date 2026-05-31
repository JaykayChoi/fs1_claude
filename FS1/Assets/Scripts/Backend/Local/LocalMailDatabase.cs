#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using Newtonsoft.Json;
using SQLite;
using UnityEngine;

namespace FS1.Backend.Local
{
    // DB-query layer for the offline `mails` table (the "DB queries" half of the
    // domain's two-class split; LocalMailBackend is the API/business half). The ONLY
    // place that knows the mails SQL + row shape (MailRow / MailRowMapper).
    //
    // The interface lets the domain's business logic be tested against a fake database
    // (no SQLite) — sidestepping the shared static async-pool crash hazard in tests
    // (LOCALBACKEND.md Testing). The concrete impl is SQLite over the shared
    // LocalBackend connection; storage is always SQLite offline, so the interface is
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
        void SeedDefaults(SQLiteConnection conn, string saveId, List<CmsDefaultMailRow> rows);
    }

    public sealed class LocalMailDatabase : ILocalMailDatabase
    {
        private readonly LocalBackend backend;

        public LocalMailDatabase(LocalBackend backend)
        {
            this.backend = backend;
        }

        public async UniTask<List<MailRow>> GetActiveSaveMailRowsAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return new List<MailRow>();
            }

            // No state filter — load every mail row for the active save (including Read /
            // RewardReceived / Deleted), exactly the rows the model needs to publish the
            // full MailStatus (the client decides what to show; the load mirrors the server,
            // which returns the whole mailbox).
            return await backend.Db.QueryAsync<MailRow>(
                "SELECT save_id, mail_id, cms_id, state, created_us, read_us, expire_us, " +
                "set_expiry_on_attachment, title, body, body_format_value, attachment, " +
                "save_version FROM mails WHERE save_id = ?",
                backend.ActiveSaveId.Value.ToString());
        }

        // Seeds the New-Game starter mails into the mails table inside the CALLER's
        // RunInTransactionAsync lambda (LocalSaveDatabase's New-Game composite), so it uses
        // only synchronous conn.* calls and never opens its own tx — the whole starter state
        // commits atomically.
        //
        // Column mapping (mirrors genv.FMail built by CreateMailFromCms):
        //   - mail_id: a minted sequential instance id (MAX+1 per save, like the items /
        //     facilities minters). The server uses a sqflake id; offline a deterministic
        //     per-save counter suffices (PK is (save_id, mail_id)).
        //   - cms_id: row.MailNo — the CMS mail TYPE (the server's mailRow.No). NOT row.No
        //     (the default-row identity).
        //   - state: Unread (the server's cms.MailStateUnread).
        //   - created_us: 0. The server stamps timeop.UnixSecNow(); offline has no Date.Now
        //     available in this deterministic seed path, and the value is a display timestamp
        //     (not cheat-relevant), so a fixed 0 is used deliberately. read_us / expire_us: 0
        //     (unread, no expiry computed offline).
        //   - set_expiry_on_attachment: 0 (CreateMailFromCms passes setExpiryOnAttach=false).
        //   - title / body: NULL — the server leaves them empty and the load resolves them
        //     from CMS (LocalMailModel.ResolveTitle/ResolveBody fall back to cms.GetMail).
        //     body_format_value: 0.
        //   - attachment: the CMS-resolved attachment JSON, re-serialized through the SAME
        //     AttachmentJson POCO the Mail LOAD reads. The server stores NULL here and its
        //     READ path falls back to cms.Mail[cmsId].Attachment (wmail.rawAttachment), but
        //     the offline Mail load has NO CMS attachment fallback (LocalMailModel parses the
        //     row column only), so the attachment MUST be materialized into the row now or
        //     offline mail would show no rewards. A CMS row with no attachment (or one that
        //     parses to empty) stores NULL.
        public void SeedDefaults(SQLiteConnection conn, string saveId, List<CmsDefaultMailRow> rows)
        {
            long nextMailId = conn.ExecuteScalar<long>(
                "SELECT IFNULL(MAX(mail_id), 0) + 1 FROM mails WHERE save_id = ?", saveId);

            foreach (CmsDefaultMailRow d in rows)
            {
                if (d.MailNoRow == null)
                {
                    // Mirror the server's skip of an unresolved default-mail row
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
                    "(save_id, mail_id, cms_id, state, created_us, read_us, expire_us, " +
                    "set_expiry_on_attachment, title, body, body_format_value, attachment, " +
                    "save_version) " +
                    "VALUES (?, ?, ?, ?, 0, 0, 0, 0, NULL, NULL, 0, ?, ?)",
                    saveId,
                    nextMailId++,
                    d.MailNoRow.No,
                    (int)EMailState.Unread,
                    attachmentJson,
                    LocalBackend.CurrentSaveVersion);
            }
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
