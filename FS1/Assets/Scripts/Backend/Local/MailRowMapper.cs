#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Core.Base;
using Newtonsoft.Json;
using SQLite;
using UnityEngine;

namespace FS1.Backend.Local
{
    // sqlite-net maps query results onto a plain class with a parameterless ctor
    // and settable properties. The L2C Mail DTO uses wrapper structs
    // (MailId/MailNo) and a List<StackDropItem> that sqlite-net cannot map directly
    // (no parameterless mapping for readonly structs / JSON columns), so this POCO uses
    // primitive columns only and MailModelEntry/the model convert to the wrappers and
    // parse the attachment JSON. Same approach as ItemRow / CrewRow / FleetRow.
    //
    // mail_id is `long` here: SQLite stores INTEGER as signed 64-bit and sqlite-net
    // binds/reads ulong as long, so the MailId(ulong) bit pattern round-trips through
    // long (same signedness handling as ItemRow's item_id).
    //
    // created_unix_sec / read_unix_sec / expire_unix_sec are PLAIN long unix-seconds timestamps (NOT I64Id
    // like Facility/Fleet *Us columns) — the Mail DTO declares them as plain `long`, so
    // they copy straight through with no wrapper cast.
    //
    // set_expiry_on_attachment is an int (0/1) — SQLite has no bool type; the model
    // converts it to the DTO's bool via `!= 0`. title / body / attachment are nullable
    // string: a mail can carry no title/body and no attachment (SQL NULL).
    //
    // public (not internal) because it crosses public boundaries:
    // ILocalMailDatabase.GetActiveSaveMailRowsAsync returns List<MailRow> and
    // LocalMailModel.LoadFrom takes IEnumerable<MailRow>, so the row must be at least
    // as accessible as those members (same reason ItemRow / CrewRow / FleetRow are
    // public). Still a plain settable POCO — sqlite-net maps onto it.
    public sealed class MailRow
    {
        [Column("user_id")]
        public long UserId { get; set; }

        [Column("mail_id")]
        public long MailId { get; set; }

        [Column("cms_id")]
        public int CmsId { get; set; }

        [Column("state")]
        public int State { get; set; }

        [Column("created_unix_sec")]
        public long CreatedUnixSec { get; set; }

        [Column("read_unix_sec")]
        public long ReadUnixSec { get; set; }

        [Column("expire_unix_sec")]
        public long ExpireUnixSec { get; set; }

        [Column("set_expiry_on_attachment")]
        public int SetExpiryOnAttachment { get; set; }

        [Column("title")]
        public string Title { get; set; }

        [Column("body")]
        public string Body { get; set; }

        [Column("body_format_value")]
        public int BodyFormatValue { get; set; }

        [Column("attachment")]
        public string Attachment { get; set; }
    }

    // Newtonsoft target for the `attachment` JSON TEXT column — a single array element of
    // the item-reward array the server stores (`[{"No":..,"Amount":..}, ...]`). Settable
    // POCO (parameterless ctor + public setters) so JsonConvert can populate it.
    //
    // ONE POCO serves BOTH directions: reading the stored array now (MapToModel parses it
    // into the model's SecureLong-wrapped attachment entries) AND the Phase-4 default-mail
    // seed write later (the seeder serializes default attachments through this same shape).
    // Keeping a single type guarantees the read and the eventual write stay byte-compatible.
    // No/Amount are PLAIN here (int/long) — the JSON-at-rest carries plaintext; the SecureLong
    // obfuscation lives only in the in-memory model (MailAttachmentEntry).
    public sealed class AttachmentJson
    {
        public int No { get; set; }

        public long Amount { get; set; }

        // Unique-item attachment support (first writer: the auction buy/cancel delivery mail —
        // the escrowed instance rides the attachment as lv + raw opt JSON; the go twin is the
        // co.stack_drop_item lv/opt fields). Stackable attachments leave both at their defaults
        // (0 / null), so the JSON-at-rest stays byte-compatible with pre-existing rows.
        // NOTE: the localbackend mail RECEIVE grant path currently folds attachments into a
        // per-item_no amount dictionary, which cannot carry lv/opt — a unique attachment grants
        // with the row's DEFAULT opt until that pipeline learns per-entry state (deferred with
        // the goods-only listable gate; see LOCALBACKEND_NO_COUNTERPART.md).
        public int Lv { get; set; }

        public string Opt { get; set; }
    }

    // Converts a primitive MailRow into the in-memory authoritative model entry
    // (LocalMailModel). The cheat-relevant numerics are wrapped: state (it gates reward
    // claiming) is cast IN through (SecureInt), and every attachment AMOUNT is cast IN
    // through (SecureLong) — which also guarantees those Secure* fields are never left
    // `default` (default(SecureInt)/default(SecureLong) deobfuscate to a plaintext 0).
    // mail_id / cms_id are identity, the three *_unix_sec columns are timestamps, the text /
    // format / expiry-flag fields are plain display data, so all of those carry over PLAIN.
    //
    // There is no public Map(MailRow) -> Mail DTO form (the Item mapper has one only
    // because LocalItemDatabase exposes a DTO-form query): the mail DTO is built inline in
    // LocalMailModel.ToStatusDtos (it needs the injected ICmsProvider to resolve
    // SenderName/SenderProfile/Title/Body), and ILocalMailDatabase exposes raw rows only,
    // so a separate Map would be both dead code and unable to reach CMS.
    internal static class MailRowMapper
    {
        // Restores a row into the in-memory authoritative model entry (LocalMailModel).
        // state -> SecureInt, each parsed attachment amount -> SecureLong; everything else
        // plain. The attachment JSON is parsed here: a null/empty column yields an empty
        // attachment list (a mail with no rewards), and a non-empty column is deserialized
        // via Newtonsoft. JsonConvert can return null for content like "null" (guarded by ??)
        // but THROWS on malformed (non-empty invalid) JSON — so the parse is wrapped in
        // try/catch and a bad column is ISOLATED to this one mail (it loads with empty
        // attachments) rather than throwing out of the post-login mail load and aborting ALL
        // mail. Only the same-assembly LocalMailModel.LoadFrom calls it, so it stays internal
        // (MailModelEntry / MailAttachmentEntry are internal model-only types).
        internal static MailModelEntry MapToModel(MailRow row)
        {
            var attachments = new List<MailAttachmentEntry>();
            if (!string.IsNullOrEmpty(row.Attachment))
            {
                try
                {
                    List<AttachmentJson> parsed =
                        JsonConvert.DeserializeObject<List<AttachmentJson>>(row.Attachment)
                        ?? new List<AttachmentJson>();
                    foreach (AttachmentJson a in parsed)
                    {
                        attachments.Add(new MailAttachmentEntry
                        {
                            No = a.No,
                            Amount = (SecureLong)a.Amount,
                        });
                    }
                }
                catch (JsonException)
                {
                    // Isolate a malformed attachment column: this mail loads with empty
                    // attachments instead of aborting the entire mail load. (A partial parse
                    // can leave some entries already added, so reset to empty for consistency.)
                    // Narrowed to JsonException (the only thing the parse can throw) to match
                    // LocalMailDatabase.BuildAttachmentJson and stop swallowing unrelated bugs.
                    Debug.LogWarning(
                        $"[MailRowMapper] bad attachment JSON for mail {row.MailId}, dropping attachments");
                    attachments = new List<MailAttachmentEntry>();
                }
            }

            return new MailModelEntry
            {
                MailId = row.MailId,
                CmsId = row.CmsId,
                State = (SecureInt)row.State,
                CreatedUnixSec = row.CreatedUnixSec,
                ReadUnixSec = row.ReadUnixSec,
                ExpireUnixSec = row.ExpireUnixSec,
                SetExpiryOnAttachment = row.SetExpiryOnAttachment != 0,
                Title = row.Title,
                Body = row.Body,
                BodyFormatValue = row.BodyFormatValue,
                Attachments = attachments,
            };
        }
    }
}
#endif
