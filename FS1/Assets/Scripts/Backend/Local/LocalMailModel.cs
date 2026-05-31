#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Network;

namespace FS1.Backend.Local
{
    // The Mail domain's in-memory authoritative model — the offline mirror of lobbyd's
    // `genv` mail store (LOCALBACKEND.md §3/§4). Mirrors LocalItemModel / LocalFleetModel:
    // it HOLDS the cheat-relevant numerics obfuscated and EMITS the PLAIN L2C MailStatus
    // DTO the MailStore already ingests, so the client Store is unchanged across
    // Dev/Release/Steam (the hard rule).
    //
    // What is wrapped and why:
    //   - State is SecureInt: it gates reward claiming (Unread/Read/RewardReceived/Deleted),
    //     so flipping it in RAM would let a cheat re-claim attachments — exactly the kind of
    //     value a memory editor targets.
    //   - Each attachment AMOUNT is SecureLong: the item-reward quantities a mail grants
    //     (the same role item AMOUNT plays in LocalItemModel).
    //   - MailId / CmsId are PLAIN: identity (the mail's id and its CMS mail-no), not economy.
    //   - CreatedUs / ReadUs / ExpireUs are PLAIN long: microsecond timestamps, not values a
    //     casual cheat targets (and the Mail DTO declares them plain `long`, unlike
    //     Facility/Fleet's I64Id *Us — so they pass straight through with no wrapper hop).
    //   - Title / Body / BodyFormatValue / SetExpiryOnAttachment are PLAIN display data.
    //
    // SenderName / SenderProfile are NOT stored in the row and NOT held here — they are
    // resolved from CMS at DTO-build time. That is why this model's ToStatusDtos takes an
    // ICmsProvider (unlike Item/Crew/Fleet, whose DTOs are fully row-derived): the Mail DTO's
    // sender fields (and the CMS fallback for Title/Body) only exist in the CMS mail row.
    //
    // Mail is LOAD-ONLY today (no IMailBackend mutation goes through this model yet), but it
    // keeps the full triad + model for genv-parity and so a future mail mutation
    // (Read/Receive/Delete) drops in identically and validates against the same protected state.
    public sealed class LocalMailModel
    {
        // The authoritative mail entries. Mutated only through LoadFrom (full replace),
        // so callers never see a partially-rebuilt list.
        private readonly List<MailModelEntry> entries = new List<MailModelEntry>();

        // Replaces the model with the active save's rows — CLEAR-THEN-LOAD, never append,
        // so a reload (e.g. switching saves) cannot leave stale entries behind (full
        // replace is the only freshness guarantee). Each entry is built via
        // MailRowMapper.MapToModel, which sets State through a (SecureInt)-cast and each
        // attachment amount through a (SecureLong)-cast from the plain row values — so no
        // Secure* field is ever left `default` (default(SecureInt)/default(SecureLong)
        // deobfuscate to a plaintext 0 a scanner could lock onto).
        public void LoadFrom(IEnumerable<MailRow> rows)
        {
            entries.Clear();
            foreach (MailRow row in rows)
            {
                entries.Add(MailRowMapper.MapToModel(row));
            }
        }

        // Builds the PLAIN L2C MailStatus mail list from the model for publishing. Takes the
        // ICmsProvider because the sender fields and the Title/Body fallback live only in CMS:
        //   - MailId: plain long -> MailId wrapper via (MailId)(ulong) (the ulong hop restores
        //     the id's bit pattern, same as LocalItemModel's item id).
        //   - CmsId: plain int -> MailNo wrapper, one cast.
        //   - State: SecureInt -> plain int -> EMailState (a `: byte` enum) via the explicit
        //     double cast (EMailState)(int) — C# does not chain the SecureInt->int implicit
        //     conversion into the int->enum conversion, so both casts are written out (the M2
        //     Secure-to-target rule).
        //   - CreatedUs / ReadUs / ExpireUs: plain long copied directly (the DTO fields are
        //     plain long — no I64Id wrapper, no cast).
        //   - AttachedItems: each model attachment -> StackDropItem with No restored to the
        //     ItemNo wrapper and Amount via the explicit double cast (I64Id)(long) (SecureLong
        //     -> plain long -> I64Id, the same M2 hop LocalItemModel's amount uses).
        //   - Title / Body: stored value when present; CMS fallback (cms.GetMail(...).Title /
        //     .Body) when the stored value is null/empty (the server stores per-mail overrides
        //     but leaves them empty for template mail, mirroring the server's CMS fallback).
        //   - SenderName / SenderProfile: resolved from the CMS mail row (never stored). A
        //     missing CMS row (cms_id not found) yields empty strings — never throws.
        public List<Mail> ToStatusDtos(ICmsProvider cms)
        {
            var mails = new List<Mail>(entries.Count);
            foreach (MailModelEntry entry in entries)
            {
                // Resolve the CMS mail row once. It may be null when the stored cms_id has no
                // CMS entry; every read below null-guards so a bad cms_id degrades to empty
                // sender/title rather than throwing during the login status publish.
                CmsMailRow cmsRow = cms.GetMail((MailNo)entry.CmsId);

                var attached = new List<StackDropItem>(entry.Attachments.Count);
                foreach (MailAttachmentEntry a in entry.Attachments)
                {
                    attached.Add(new StackDropItem
                    {
                        No = (ItemNo)a.No,
                        Amount = (I64Id)(long)a.Amount,
                    });
                }

                mails.Add(new Mail
                {
                    MailId = (MailId)(ulong)entry.MailId,
                    CmsId = (MailNo)entry.CmsId,
                    State = (EMailState)(int)entry.State,
                    CreatedUs = entry.CreatedUs,
                    ReadUs = entry.ReadUs,
                    ExpireUs = entry.ExpireUs,
                    SetExpiryOnAttachment = entry.SetExpiryOnAttachment,
                    Title = ResolveTitle(entry, cmsRow),
                    Body = ResolveBody(entry, cmsRow),
                    BodyFormatValue = entry.BodyFormatValue,
                    AttachedItems = attached,
                    SenderName = cmsRow?.SenderName ?? string.Empty,
                    SenderProfile = cmsRow?.SenderProfile ?? string.Empty,
                });
            }
            return mails;
        }

        // Title fallback: the stored per-mail title wins when present; otherwise the CMS
        // template title (empty when the CMS row is missing). Mirrors the server, which
        // leaves the stored title empty for template mail and resolves it from CMS.
        private static string ResolveTitle(MailModelEntry entry, CmsMailRow cmsRow)
        {
            if (!string.IsNullOrEmpty(entry.Title))
            {
                return entry.Title;
            }
            return cmsRow?.Title ?? string.Empty;
        }

        // Body fallback: same rule as ResolveTitle for the mail body.
        private static string ResolveBody(MailModelEntry entry, CmsMailRow cmsRow)
        {
            if (!string.IsNullOrEmpty(entry.Body))
            {
                return entry.Body;
            }
            return cmsRow?.Body ?? string.Empty;
        }
    }

    // One mail in the authoritative model. Settable plain class (not a readonly record) so
    // MailRowMapper.MapToModel can build it field-by-field, mirroring the MailRow POCO style.
    // `internal` (not private) because MailRowMapper lives in a sibling file and constructs
    // it; it is not part of the public model surface.
    //
    // State is SecureInt (gates reward claiming); MailId/CmsId are plain identity; the three
    // *_us fields are plain long timestamps; Title/Body/BodyFormatValue/SetExpiryOnAttachment
    // are plain display data; Attachments holds per-item entries whose Amount is SecureLong.
    internal sealed class MailModelEntry
    {
        public long MailId { get; set; }

        public int CmsId { get; set; }

        public SecureInt State { get; set; }

        public long CreatedUs { get; set; }

        public long ReadUs { get; set; }

        public long ExpireUs { get; set; }

        public bool SetExpiryOnAttachment { get; set; }

        public string Title { get; set; }

        public string Body { get; set; }

        public int BodyFormatValue { get; set; }

        public List<MailAttachmentEntry> Attachments { get; set; } = new List<MailAttachmentEntry>();
    }

    // One attachment (item reward) inside a mail's in-memory model entry. No is the plain
    // item-no; Amount is SecureLong — the reward quantity is the cheat-relevant numeric a
    // memory editor would target, so it is obfuscated in RAM and only deobfuscated when the
    // PLAIN StackDropItem DTO is built. `internal` for the same reason as MailModelEntry.
    internal sealed class MailAttachmentEntry
    {
        public int No { get; set; }

        public SecureLong Amount { get; set; }
    }
}
#endif
