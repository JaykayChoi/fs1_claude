#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Network;

namespace FS1.Backend.Local.World
{
    // SERVER-PARITY: go/lobbyd/world/wmail/mail.go#ResolveAttachment — change both sides
    // The localbackend `world/wmail` mirror — the consolidation point for the mail-DOMAIN logic the
    // go server's `world/wmail` package owns: attachment resolve/presence, the per-item_no
    // attachment fold, the set_expiry_on_attachment expiry rule, the wall-clock time source,
    // the mailbox-size cap, and the memory-apply state flips (read/receive/delete). Method
    // names map 1:1 against go `wmail` (ResolveAttachment / HasAttachment / ApplyRead /
    // ApplyReceive / ApplyDelete) so the localbackend authority greps against the same vocabulary as
    // the go server it mirrors (route -> world -> store), plus the localbackend-only helpers
    // (FoldAttachments / AccumulateAttachments / ComputeExpiry / NowSec / MailboxCap) that live on
    // this world, not the route.
    //
    // What stays on the ROUTE (LocalMailBackend), NOT here — exactly as go keeps the request
    // envelope in `route/mail`, never `wmail`: the per-backend mutationLock, the SQLite tx (the
    // db.SetMail*Async calls), the LoadedForSaveId freshness guard, every eventBus.Publish, the
    // item-economy (the LocalItemWorld ValidateOptionalDiff/ApplyGrantedRows/BuildGrantedItemDiff
    // calls — UNCHANGED), the GetItem accumulation tx hook (trackBackend Prepare/ApplyAndPublish),
    // and the facility/crew grant side-effect publish (LocalGrantSideEffectPublisher). This world
    // is the pure domain-logic / model-op layer those handlers call.
    //
    // A DI singleton over the SHARED Secure* LocalMailModel (the same instance the Mail loader
    // fills and every Read/Receive/Delete validates against). The state-flip helpers wrap the
    // model's Mark* mutations (mutate-after-commit, R9): the route owns the tx + freshness guard
    // + publish; this world only flips the in-memory model AFTER the route's tx commits.
    //
    // No go-style lazy EnsureMailbox / LoadMailbox / CreateMailFromCms analog is exposed: the
    // localbackend mail load differs structurally — it is LocalMailDatabase.GetActiveSaveMailRowsAsync
    // + LocalMailModel.LoadFrom (eager, clear-then-replace at login), with NO pending-mail
    // delivery queue (LOCALBACKEND.md §2 — cheat/pendingMail is intentionally not mirrored
    // in the localbackend). Forcing a same-named thin method here would be a bad fit, so the load path stays
    // on the backend/database/model and is deliberately omitted from this world.
    public sealed class LocalMailWorld
    {
        // The mailbox capacity cap for receiveAll — bounds the tx size. Mirrors the go server's
        // cms.MailboxSize; both sides are fed by the same Const.xlsx CMS source (FS1.Cms.MailboxSize
        // here, cms.MailboxSize in go), so the value must never be hardcoded on either side.
        // Localbackend single-player mailboxes are far below this, so the cap effectively never
        // trims, but it keeps the receiveAll tx bounded for parity with go handleReceiveAll.
        private static int MailboxSizeCap => FS1.Cms.MailboxSize.Value;

        // The Mail in-memory authority — the SHARED DI singleton the loader fills. The state-flip
        // helpers mutate THIS instance (the same one the route validates against), so the model
        // and the route's tx stay in lockstep.
        private readonly LocalMailModel model;

        // CMS — the set_expiry_on_attachment rule reads the mail's CMS row (RetensionSec) to
        // compute the new expiry.
        private readonly ICmsProvider cms;

        public LocalMailWorld(LocalMailModel model, ICmsProvider cms)
        {
            this.model = model;
            this.cms = cms;
        }

        // SERVER-PARITY (INTENTIONAL DIVERGENCE): wall-clock (DateTimeOffset.UtcNow) instead of
        // timeop.UnixSecNow() — localbackend has no go server time source; a clock rollback defeating
        // mail expiry is an accepted casual-cheat hole (STEAM_BUILD_MODE.md §Cheat-Defense Policy).
        // The current time in unix SECONDS — the unit the mails *_unix_sec columns + the model
        // timestamps use, matching go (wmail/mail.go stamps mail.X Time.Unix() = unix seconds;
        // proto _unix_sec = "unix epoch seconds"). The localbackend L2C DTO must emit the same unit as go.
        //
        // WALL-CLOCK by design, NOT the server-aligned IGameClock: localbackend mail (and the dev
        // Cheat backend) stamp expiry from DateTimeOffset.UtcNow because there is no go server
        // time offline — wall-clock is the only source. A system-clock rollback defeating
        // mail expiry is an accepted casual-cheat hole within the documented ceiling
        // (STEAM_BUILD_MODE.md), not a defect. (Fleet uses IGameClock for server-aligned
        // fleet MOTION — a different concern from expiry.)
        public long NowSec()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        // The mailbox capacity cap for receiveAll (go cms.MailboxSize) — the route trims its
        // eligible batch to this size.
        public int MailboxCap()
        {
            return MailboxSizeCap;
        }

        // SERVER-PARITY: go/lobbyd/world/wmail/mail.go#HasAttachment — change both sides
        // Cheap attachment-presence check (go wmail.HasAttachment): true when the mail carries
        // at least one attachment entry. The Receive reject (MailNoAttachment) and the
        // receiveAll/delete eligibility checks gate on this.
        internal bool HasAttachment(MailModelEntry entry)
        {
            return entry != null && entry.Attachments.Count > 0;
        }

        // SERVER-PARITY: go/lobbyd/world/wmail/mail.go#ResolveAttachment — change both sides
        // Resolves a mail's attachment rewards into per-item_no totals (go wmail.ResolveAttachment
        // — in the localbackend the attachments are already materialized on the model entry, so this folds
        // them; there is no DbAttachment > CMS resolution hop in the localbackend because the load path
        // materializes the attachment list at seed/insert time). A mail listing the same item_no
        // twice grants the summed amount once (the items-table one-row-per-stack invariant + go's
        // IncItemGroupToDiff accumulation). Delegates to AccumulateAttachments.
        internal Dictionary<int, long> ResolveAttachment(MailModelEntry entry)
        {
            return FoldAttachments(entry);
        }

        // Folds one mail's attachments into per-item_no totals (a mail may list the same item_no
        // twice; the items table holds one row per stack item_no, so they must sum).
        internal Dictionary<int, long> FoldAttachments(MailModelEntry entry)
        {
            var grants = new Dictionary<int, long>();
            AccumulateAttachments(entry, grants);
            return grants;
        }

        // Adds one mail's attachments to a running per-item_no grant dict (used by both single
        // receive's fold and receiveAll's per-mail fold).
        internal void AccumulateAttachments(MailModelEntry entry, Dictionary<int, long> grants)
        {
            foreach (MailAttachmentEntry a in entry.Attachments)
            {
                grants.TryGetValue(a.No, out long running);
                grants[a.No] = running + (long)a.Amount;
            }
        }

        // Returns the NEW expiry to write on receive, or null = leave the mail's expire_unix_sec UNTOUCHED.
        // Mirrors go: handleReceive computes a non-zero expireTime ONLY for a set_expiry mail whose CMS
        // row has RetensionSec > 0 (expiry = nowSec + RetensionSec, unix seconds — added directly, no
        // *1e6), and ApplyReceive writes it `if !expireTime.IsZero()`. A non-set_expiry mail (or a
        // set_expiry mail with no retention) has no new expiry, so go touches nothing — we return null
        // and the receive path skips both the DB and the model expire_unix_sec write (B2).
        internal long? ComputeExpiry(MailModelEntry entry, long nowSec)
        {
            if (!entry.SetExpiryOnAttachment)
            {
                return null;
            }
            CmsMailRow cmsRow = cms.GetMail((MailNo)entry.CmsId);
            if (cmsRow != null && cmsRow.RetensionSec > 0)
            {
                return nowSec + cmsRow.RetensionSec;
            }
            return null;
        }

        // SERVER-PARITY: go/lobbyd/world/wmail/mail.go#ApplyRead — change both sides
        // Memory-apply UNREAD -> READ (go wmail.ApplyRead) — the post-commit half of ReadAsync.
        // Wraps the model's MarkRead. The route has already filtered to eligible Unread mails
        // (idempotent skip), so this is a pure apply with no re-check. MUST be called post-commit
        // by the route (mutate-after-commit); the route owns the tx + publish.
        internal void ApplyRead(MailModelEntry entry, long readUnixSec)
        {
            model.MarkRead(entry, readUnixSec);
        }

        // SERVER-PARITY: go/lobbyd/world/wmail/mail.go#ApplyReceive — change both sides
        // Memory-apply -> REWARD_RECEIVED (+ expiry) (go wmail.ApplyReceive) — the post-commit
        // half of ReceiveAsync/ReceiveAllAsync. Wraps the model's MarkRewardReceived. MUST be
        // called post-commit by the route (mutate-after-commit); the route owns the tx + publish.
        internal void ApplyReceive(MailModelEntry entry, long? expireUnixSec)
        {
            model.MarkRewardReceived(entry, expireUnixSec);
        }

        // SERVER-PARITY: go/lobbyd/world/wmail/mail.go#ApplyDelete — change both sides
        // SERVER-PARITY (INTENTIONAL DIVERGENCE): soft-delete (state=Deleted, row kept, filtered
        // in ToStatusDtos) vs go hard delete(mailbox.Mails, id) — localbackend keeps the row for
        // the freshness guard and model integrity; go removes the entry from the in-memory map.
        // Memory-apply soft-delete (go wmail.ApplyDelete) — the post-commit half of DeleteAsync.
        // Wraps the model's MarkDeleted (state=Deleted, the row is kept exactly as the go server's
        // soft delete). MUST be called post-commit by the route (mutate-after-commit); the route
        // owns the tx + publish.
        internal void ApplyDelete(MailModelEntry entry)
        {
            model.MarkDeleted(entry);
        }
    }
}
#endif
