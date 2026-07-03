#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Network;

namespace FS1.Backend.Local
{
    // The Mail domain's in-memory authoritative model — the localbackend mirror of lobbyd's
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
    //   - CreatedUnixSec / ReadUnixSec / ExpireUnixSec are PLAIN long: unix-seconds timestamps, not values a
    //     casual cheat targets (and the Mail DTO declares them plain `long`, unlike
    //     Facility/Fleet's I64Id *Us — so they pass straight through with no wrapper hop).
    //   - Title / Body / BodyFormatValue / SetExpiryOnAttachment are PLAIN display data.
    //
    // SenderName / SenderProfile are NOT stored in the row and NOT held here — they are
    // resolved from CMS at DTO-build time. That is why this model's ToStatusDtos takes an
    // ICmsProvider (unlike Item/Crew/Fleet, whose DTOs are fully row-derived): the Mail DTO's
    // sender fields (and the CMS fallback for Title/Body) only exist in the CMS mail row.
    //
    // This model is BOTH loaded (LoadAndPublishAsync) AND mutated by the IMailBackend paths —
    // Read / Receive / ReceiveAll / Delete validate against it and flip it via the Mark* helpers,
    // exactly like the other mutation-domain models. It holds the full triad + Secure* state for
    // genv-parity so every mutation validates against the same protected state.
    public sealed class LocalMailModel
    {
        // The authoritative mail entries. Mutated only through LoadFrom (full replace) and
        // the Mark* mutation helpers, so callers never see a partially-rebuilt list.
        private readonly List<MailModelEntry> entries = new List<MailModelEntry>();

        // The save id the model was last loaded for — the localbackend freshness stamp the Mail
        // mutations gate on (mirrors LocalFacilityModel.LoadedForSaveId). null until the
        // first LoadFrom; a mismatch against backend.ActiveSaveId means the singleton model
        // is stale for a different save and every mutation must reject InvalidState (go has
        // no analogue — its genv is always the live session — but in the localbackend a DI singleton can
        // outlive a save switch). SaveId? (the same Guid-backed type as backend.ActiveSaveId;
        // SaveId's == lifts cleanly to nullable operands) so "never loaded" is distinct from
        // "loaded for the empty-Guid save".
        public SaveId? LoadedForSaveId { get; private set; }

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

        // Overload that ALSO stamps the loaded save id (the freshness guard's source). The
        // load-only path (LocalMailBackend.LoadAndPublishAsync) calls this so the Mail
        // mutations can later assert the model was loaded for the active save. The stamp is
        // separate from LoadFrom(rows) so the existing load-test seam (which calls
        // LoadFrom(rows) directly) is unaffected.
        public void LoadFrom(IEnumerable<MailRow> rows, SaveId loadedForSaveId)
        {
            LoadFrom(rows);
            LoadedForSaveId = loadedForSaveId;
        }

        // Finds the mail entry by its instance id (mail_id). Returns true + the entry when
        // present (the localbackend mirror of `mail, ok := mailbox.Mails[id]`); false when absent
        // so a caller rejects MailNotFound without a NullReferenceException. The mutations
        // resolve the entry against THIS in-memory model, never the display-cache MailStore.
        internal bool TryGetEntry(long mailId, out MailModelEntry entry)
        {
            foreach (MailModelEntry e in entries)
            {
                if (e.MailId == mailId)
                {
                    entry = e;
                    return true;
                }
            }
            entry = null;
            return false;
        }

        // Flips an Unread mail to Read and stamps read_unix_sec — the post-commit half of ReadAsync
        // (mutate-after-commit). State is re-wrapped through (SecureInt) so the Secure* field
        // is never left `default`. The caller has already filtered to eligible Unread mails
        // (idempotent skip of already-Read), so this is a pure apply with no re-check.
        internal void MarkRead(MailModelEntry entry, long readUnixSec)
        {
            entry.State = (SecureInt)(int)EMailState.Read;
            entry.ReadUnixSec = readUnixSec;
        }

        // Flips a receivable mail to RewardReceived and stamps a computed expiry ONLY when one was
        // produced — the post-commit half of ReceiveAsync/ReceiveAllAsync. expireUnixSec == null means a
        // non-set_expiry mail (no new expiry), so the existing ExpireUnixSec is LEFT UNTOUCHED, mirroring go
        // ApplyReceive's `if !expireTime.IsZero()` (B2). A non-null value (set_expiry with retention) is
        // written. State re-wrapped through (SecureInt).
        internal void MarkRewardReceived(MailModelEntry entry, long? expireUnixSec)
        {
            entry.State = (SecureInt)(int)EMailState.RewardReceived;
            if (expireUnixSec.HasValue)
            {
                entry.ExpireUnixSec = expireUnixSec.Value;
            }
        }

        // Flips a mail to Deleted — the post-commit half of DeleteAsync. The localbackend soft
        // delete keeps the row (state=Deleted) exactly as the go server does (it does not drop
        // the row), so the load still returns it and the client filters Deleted out of the
        // displayed mailbox. State re-wrapped through (SecureInt).
        internal void MarkDeleted(MailModelEntry entry)
        {
            entry.State = (SecureInt)(int)EMailState.Deleted;
        }

        // Enumerates the mails eligible for receiveAll: Unread or Read AND carrying at least
        // one attachment (a RewardReceived/Deleted mail, or an attachment-less mail, is not
        // eligible). Mirrors go handleReceiveAll's filter (state Unread|Read + HasAttachment;
        // the expiry skip is applied by the caller, which knows `now`). Returns a snapshot
        // list so the caller can iterate while the mutation mutates the same entries.
        internal List<MailModelEntry> EnumerateReceivable()
        {
            var result = new List<MailModelEntry>();
            foreach (MailModelEntry e in entries)
            {
                var state = (EMailState)(int)e.State;
                bool claimable = state == EMailState.Unread || state == EMailState.Read;
                if (claimable && e.Attachments.Count > 0)
                {
                    result.Add(e);
                }
            }
            return result;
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
        //   - CreatedUnixSec / ReadUnixSec / ExpireUnixSec: plain long copied directly (the DTO fields are
        //     plain long — no I64Id wrapper, no cast).
        //   - AttachedItems: each model attachment -> StackDropItem with No restored to the
        //     ItemNo wrapper and Amount via the explicit double cast (I64Id)(long) (SecureLong
        //     -> plain long -> I64Id, the same M2 hop LocalItemModel's amount uses).
        //   - Title / Body: stored value when present; CMS fallback (cms.GetMail(...).Title /
        //     .Body) when the stored value is null/empty (the go server stores per-mail overrides
        //     but leaves them empty for template mail, mirroring the go server's CMS fallback).
        //   - SenderName / SenderProfile: resolved from the CMS mail row (never stored). A
        //     missing CMS row (cms_id not found) yields empty strings — never throws.
        public List<Mail> ToStatusDtos(ICmsProvider cms, long nowSec)
        {
            var mails = new List<Mail>(entries.Count);
            foreach (MailModelEntry entry in entries)
            {
                // Skip deleted + expired mails, mirroring go wmail.ToProtoMails
                // (world/wmail/mail.go:309-318): a Deleted-state mail should not surface (it
                // inflates TotalCount and reappears after a client delete), and an expired mail
                // is filtered at READ time because the in-memory model may still hold a mail
                // whose expiry passed since it was loaded (an expired-unread one would otherwise
                // keep raising the unread badge). Offline expiry basis is wall-clock seconds
                // (nowSec = LocalMailWorld.NowSec), the designed localbackend divergence
                // (LOCALBACKEND.md §4); ExpireUnixSec == 0 means no expiry (go's ExpireTime.IsZero()).
                if ((EMailState)(int)entry.State == EMailState.Deleted)
                {
                    continue;
                }
                if (entry.ExpireUnixSec != 0 && entry.ExpireUnixSec < nowSec)
                {
                    continue;
                }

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
                    CreatedUnixSec = entry.CreatedUnixSec,
                    ReadUnixSec = entry.ReadUnixSec,
                    ExpireUnixSec = entry.ExpireUnixSec,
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
        // template title (empty when the CMS row is missing). Mirrors the go server, which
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
    // *_unix_sec fields are plain long unix-seconds timestamps; Title/Body/BodyFormatValue/SetExpiryOnAttachment
    // are plain display data; Attachments holds per-item entries whose Amount is SecureLong.
    internal sealed class MailModelEntry
    {
        public long MailId { get; set; }

        public int CmsId { get; set; }

        public SecureInt State { get; set; }

        public long CreatedUnixSec { get; set; }

        public long ReadUnixSec { get; set; }

        public long ExpireUnixSec { get; set; }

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
