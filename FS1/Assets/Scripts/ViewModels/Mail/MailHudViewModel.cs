using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.Network.L2C;
using FS1.Backend;
using MailData = FS1.Network.Mail;

namespace FS1.ViewModels.Mail
{
    /// <summary>
    /// Presentation logic for the mail HUD. Exposes the mail list, selected
    /// mail state, and commands (select/read, receive, receiveAll, delete)
    /// to <see cref="FS1.Views.Mail.MailHudView"/>.
    ///
    /// Subscribes to <see cref="IMailStore.MailsChanged"/> so the View is
    /// notified whenever the underlying store mutates (status refresh,
    /// read ACK, receive ACK, delete ACK).
    /// </summary>
    public sealed class MailHudViewModel : ViewModelBase
    {
        private readonly IMailStore store;
        private readonly IMailBackend mailBackend;
        private readonly IMailHudService mailHudService;
        private readonly ICmsProvider cms;
        private readonly IGameClock gameClock;
        private readonly IRewardPresentationService rewardPresentationService;

        // Read-only display caches used by the single-receive storage-cap pre-flight
        // (GetReceiveBlockKey). The receive grant is server-authoritative; these only mirror
        // the same Goods-cap math the go server / localbackend storage guard applies, so a
        // doomed single receive is blocked with a ConstraintMessage toast instead of round-
        // tripping into a server-error toast. (모두 받기 is intentionally NOT guarded — it is a
        // server-side claim-what-fits loop; see MailHudView.OnReceiveAllClicked.)
        private readonly IItemStore itemStore;
        private readonly IFacilityStore facilityStore;

        // Track selected mail by MailId, not by Mail reference. The store
        // replaces its internal list on every mutation response, so any
        // cached Mail object becomes stale. We resolve the live Mail via
        // store.Mails.FirstOrDefault each time StateChanged fires.
        private readonly ReactiveProperty<MailId?> selectedMailId =
            new ReactiveProperty<MailId?>(null);

        private readonly ReactiveProperty<bool> isLoading =
            new ReactiveProperty<bool>(false);

        /// <summary>
        /// Mail list sorted by CreatedUnixSec descending (newest first). Delegates
        /// directly to the store — the store already sorts on every mutation.
        /// </summary>
        public IReadOnlyList<MailData> Mails => store.Mails;

        /// <summary>Currently selected mail resolved from the live store list.</summary>
        public MailData SelectedMail =>
            selectedMailId.Value.HasValue
                ? store.Mails.FirstOrDefault(m => m.MailId == selectedMailId.Value.Value)
                : null;

        /// <summary>Reactive wrapper so the View can subscribe to selection changes.</summary>
        public IReadOnlyReactiveProperty<MailId?> SelectedMailId => selectedMailId;

        public IReadOnlyReactiveProperty<bool> IsLoading => isLoading;

        /// <summary>Count of mails with State == Unread.</summary>
        public int UnreadCount => store.UnreadCount;

        /// <summary>Total mail count in the store.</summary>
        public int TotalCount => store.Mails.Count;

        /// <summary>
        /// Fired when the mail list changes or the selection changes.
        /// The View subscribes to this single event to repaint.
        /// </summary>
        public event Action StateChanged;

        public MailHudViewModel(
            IMailStore store,
            IMailBackend mailBackend,
            IMailHudService mailHudService,
            ICmsProvider cms,
            IGameClock gameClock,
            IRewardPresentationService rewardPresentationService,
            IItemStore itemStore,
            IFacilityStore facilityStore)
        {
            this.store = store;
            this.mailBackend = mailBackend;
            this.mailHudService = mailHudService;
            this.cms = cms;
            this.gameClock = gameClock;
            this.rewardPresentationService = rewardPresentationService;
            this.itemStore = itemStore;
            this.facilityStore = facilityStore;

            store.MailsChanged += OnMailsChanged;
        }

        // ───────────────────── Commands ─────────────────────

        /// <summary>
        /// Select a mail by ID. If the mail is unread, also sends ReqMailRead
        /// to the server so it transitions to Read state.
        /// </summary>
        public void SelectMail(MailId id)
        {
            selectedMailId.Value = id;

            MailData mail = SelectedMail;
            if (mail != null && mail.State == EMailState.Unread)
            {
                // Fire-and-forget: the store will re-fetch status on the
                // MailRead ACK, which triggers MailsChanged → StateChanged.
                mailBackend.ReadAsync(new List<MailId> { id }).Forget();
            }

            StateChanged?.Invoke();
        }

        /// <summary>Receive (claim) the attachment of a single mail.</summary>
        public async UniTaskVoid ReceiveMailAsync(MailId id)
        {
            // Re-entry is gated by the global server-request input blocker (the decorated
            // IMailBackend raises the cover); isLoading now only drives the View's loading visual.
            isLoading.Value = true;
            try
            {
                NetworkResponse<MailReceive> resp = await mailBackend.ReceiveAsync(id);
                // On success, open the 보상 획득 popup from the server-granted ItemDiff (the same
                // positive delta ItemStore applied). ShowFromDiff opens nothing for a null/empty
                // or all-non-positive grant, so a no-attachment / facility-crew-only mail is a no-op.
                if (resp.IsSuccess && resp.Data != null)
                {
                    rewardPresentationService.ShowFromDiff(resp.Data.ItemDiff);
                }
            }
            catch (OperationCanceledException)
            {
                // Normal on teardown (popup closed / scene unload mid-request) — not an error.
                // Matches the OCE-first idiom of the sibling receive / icon-load catches.
            }
            catch (Exception e)
            {
                // The backend wraps errors in NetworkResponse, so a throw here is unexpected. Log
                // it with method context rather than leaving it to the global unobserved-UniTask
                // handler; the finally still resets the loading flag.
                UnityEngine.Debug.LogException(e);
            }
            finally
            {
                isLoading.Value = false;
            }
        }

        /// <summary>Receive all claimable attachments at once.</summary>
        public async UniTaskVoid ReceiveAllAsync()
        {
            // Re-entry gated globally by the input blocker; isLoading only drives the View visual.
            isLoading.Value = true;
            try
            {
                NetworkResponse<MailReceiveAll> resp = await mailBackend.ReceiveAllAsync();
                // Same as single receive: open the popup from the aggregated granted ItemDiff.
                if (resp.IsSuccess && resp.Data != null)
                {
                    rewardPresentationService.ShowFromDiff(resp.Data.ItemDiff);
                }
            }
            catch (OperationCanceledException)
            {
                // Normal on teardown (popup closed / scene unload mid-request) — not an error.
                // Matches the OCE-first idiom of the sibling receive / icon-load catches.
            }
            catch (Exception e)
            {
                // The backend wraps errors in NetworkResponse, so a throw here is unexpected. Log
                // it with method context rather than leaving it to the global unobserved-UniTask
                // handler; the finally still resets the loading flag.
                UnityEngine.Debug.LogException(e);
            }
            finally
            {
                isLoading.Value = false;
            }
        }

        /// <summary>
        /// Delete all mails that have already been read (State == Read or
        /// RewardReceived). Collects matching IDs and sends a single batch
        /// request to the server.
        /// </summary>
        public async UniTaskVoid DeleteReadMailsAsync()
        {
            // Re-entry gated globally by the input blocker; isLoading only drives the View visual.
            // Collect deletable mails: RewardReceived (attachment already claimed),
            // or Read with no attachment. Read mails WITH unreceived attachment
            // are excluded — the server rejects deletion of those (CodeMailHasAttachment).
            var ids = new List<MailId>();
            for (int i = 0; i < store.Mails.Count; i++)
            {
                MailData mail = store.Mails[i];
                if (mail.State == EMailState.RewardReceived)
                {
                    ids.Add(mail.MailId);
                }
                else if (mail.State == EMailState.Read && !HasAttachment(mail))
                {
                    ids.Add(mail.MailId);
                }
            }

            if (ids.Count == 0)
            {
                return;
            }

            isLoading.Value = true;
            try
            {
                await mailBackend.DeleteAsync(ids);
            }
            finally
            {
                isLoading.Value = false;
            }
        }

        // ───────────────────── Helpers ─────────────────────

        /// <summary>True if the mail has at least one attached item.</summary>
        public bool HasAttachment(MailData mail)
        {
            return mail.AttachedItems != null && mail.AttachedItems.Count > 0;
        }

        /// <summary>
        /// True if the mail's attachment can be claimed: has items AND the
        /// reward has not already been received.
        /// </summary>
        public bool CanReceive(MailData mail)
        {
            return mail.State != EMailState.RewardReceived && HasAttachment(mail);
        }

        // Client-side pre-flight for 받기 (mail receive): returns the ConstraintMessage key
        // to toast when claiming THIS mail's attachment now would overflow settlement storage
        // — the go server / localbackend storage-capacity gate would reject the whole grant
        // with the same effect, so block it here instead of round-tripping into a server-error
        // toast. Returns null when the receive fits (or the mail / its Goods grant is empty).
        //
        // Mirrors ProductionPopupViewModel.GetCollectBlockKey: used (the sum of all held Goods
        // amounts) + the Goods portion of the attachment must not exceed the placed storage's
        // Capacity. Only EItemType.Goods attachments count — items / crew / facility do not
        // consume settlement storage (the same filter the server and IItemStore.GoodsAmountSum use).
        public string GetReceiveBlockKey(MailId id)
        {
            MailData mail = store.Mails.FirstOrDefault(m => m.MailId == id);
            if (mail == null)
            {
                return null;
            }
            long goodsGrant = SumGoodsGrant(mail);
            return goodsGrant > 0 && WouldOverflowStorage(goodsGrant) ? "Loc_StorageFull" : null;
        }

        // Sum of a mail's Goods-typed attachment amounts (non-Goods attachments excluded — they
        // do not consume settlement storage). A null CMS row is skipped defensively.
        private long SumGoodsGrant(MailData mail)
        {
            if (mail.AttachedItems == null)
            {
                return 0;
            }
            long total = 0;
            for (int i = 0; i < mail.AttachedItems.Count; i++)
            {
                StackDropItem attach = mail.AttachedItems[i];
                CmsItemRow row = cms?.GetItem(attach.No.Value);
                if (row != null && row.ItemType == EItemType.Goods)
                {
                    total += (long)attach.Amount;
                }
            }
            return total;
        }

        // True when the held Goods sum + the incoming Goods grant would exceed the placed
        // storage's Capacity (0 when no storage is placed — the same source GoodsAmountSum /
        // PlacedStorageLevel the TopBar and ProductionPopupViewModel use).
        private bool WouldOverflowStorage(long goodsGrant)
        {
            long max = 0;
            int? level = facilityStore.PlacedStorageLevel;
            if (level != null)
            {
                CmsStorageLevelRow storageRow = cms?.GetStorageLevel(level.Value);
                if (storageRow != null)
                {
                    max = storageRow.Capacity;
                }
            }
            return itemStore.GoodsAmountSum + goodsGrant > max;
        }

        /// <summary>
        /// Returns the sender display name. Falls back to a generic label
        /// if the mail's SenderName field is empty.
        /// </summary>
        public string GetSenderName(MailData mail)
        {
            if (!string.IsNullOrEmpty(mail.SenderName))
            {
                return mail.SenderName;
            }
            return "System";
        }

        /// <summary>
        /// Format the remaining time until the mail expires as a human-readable
        /// Korean string, e.g. "3일 14시간 후 만료". Uses IGameClock for
        /// server-synchronized current time.
        /// </summary>
        public string GetFormattedExpiry(MailData mail)
        {
            if (mail.ExpireUnixSec <= 0)
            {
                return "";
            }

            // ExpireUnixSec is Unix epoch seconds (server sends time.Time.Unix()).
            long nowSec = gameClock.GetUnixSec();
            long expireSec = mail.ExpireUnixSec;
            long remainSec = expireSec - nowSec;

            if (remainSec <= 0)
            {
                return "만료됨";
            }

            long days = remainSec / 86400;
            long hours = (remainSec % 86400) / 3600;

            if (days > 0)
            {
                return $"{days}일 {hours}시간 후 만료";
            }
            if (hours > 0)
            {
                return $"{hours}시간 후 만료";
            }

            long minutes = remainSec / 60;
            return $"{minutes}분 후 만료";
        }

        /// <summary>
        /// Format CreatedUnixSec (Unix epoch seconds) as "yyyy/MM/dd  HH:mm".
        /// </summary>
        public string GetFormattedDate(MailData mail)
        {
            long sec = mail.CreatedUnixSec;
            DateTimeOffset dto = DateTimeOffset.FromUnixTimeSeconds(sec);
            // Display in local time zone for the player.
            return dto.ToLocalTime().ToString("yyyy/MM/dd  HH:mm");
        }

        /// <summary>
        /// Returns a short text representation of the attachment for the mail
        /// row reward chip, e.g. "x200" for the first item's amount.
        /// </summary>
        public string GetAttachmentPreview(MailData mail)
        {
            if (mail.AttachedItems == null || mail.AttachedItems.Count == 0)
            {
                return "";
            }

            StackDropItem first = mail.AttachedItems[0];
            return $"x{first.Amount}";
        }

        /// <summary>
        /// Returns the mail body with format placeholders replaced based on the
        /// CMS mail row's BodyFormatType:
        ///   None (0)   — body as-is.
        ///   Num (1)    — replace "{}" with BodyFormatValue number.
        ///   Cms (2)    — replace "{}" with the Name column from the CMS table
        ///                referenced by BodyFormatCmsTable, row No = BodyFormatValue.
        ///   String (3) — replace "{}" with BodyFormatValue as string.
        /// </summary>
        public string GetFormattedBody(MailData mail)
        {
            string body = mail.Body ?? "";
            if (string.IsNullOrEmpty(body))
            {
                return body;
            }

            CmsMailRow cmsRow = cms.GetMail(mail.CmsId.Value);
            if (cmsRow == null)
            {
                return body;
            }

            string value;
            switch (cmsRow.BodyFormatType)
            {
                case EMailBodyFormatType.Num:
                    value = mail.BodyFormatValue.ToString();
                    break;
                case EMailBodyFormatType.Cms:
                    value = ResolveCmsFormatValue(
                        cmsRow.BodyFormatCmsTable, mail.BodyFormatValue);
                    if (value == null) return body;
                    break;
                case EMailBodyFormatType.String:
                    value = mail.BodyFormatValue.ToString();
                    break;
                default:
                    return body;
            }

            // Replace both {0} and {} patterns — CMS body text uses {0}
            // (C# string.Format style), some may use plain {}.
            return body.Replace("{0}", value).Replace("{}", value);
        }

        /// <summary>
        /// Resolve CMS table name + row No to the row's Name field.
        /// Uses the injected ICmsProvider. Each CMS table has a Name
        /// property via CmsLocalization. For tables that lack a direct Name
        /// (e.g. Facility, Crew), the FK ItemNoRow.Name is used.
        /// </summary>
        private string ResolveCmsFormatValue(string tableName, int no)
        {
            if (string.IsNullOrEmpty(tableName) || no <= 0)
            {
                return null;
            }

            switch (tableName.ToLower())
            {
                case "item":
                    CmsItemRow itemRow = cms.GetItem(no);
                    return itemRow?.Name;
                case "facility":
                    CmsFacilityRow facRow = cms.GetFacility(no);
                    return facRow?.ItemNoRow?.Name;
                case "crew":
                    CmsCrewRow crewRow = cms.GetCrew(no);
                    return crewRow?.ItemNoRow?.Name;
                case "port":
                    CmsPortRow portRow = cms.GetPort(no);
                    return portRow?.Name;
                default:
                    return null;
            }
        }

        // ───────────────────── Internal ─────────────────────

        /// <summary>
        /// Called when the store's mail list mutates. Re-validates the
        /// selected mail (it may have been deleted) and notifies the View.
        /// </summary>
        private void OnMailsChanged()
        {
            // If the currently selected mail no longer exists in the updated
            // list (e.g. after a delete), clear the selection.
            if (selectedMailId.Value.HasValue)
            {
                MailData resolved = SelectedMail;
                if (resolved == null)
                {
                    selectedMailId.Value = null;
                }
            }

            // Auto-select the first mail if nothing is selected and mails exist.
            if (!selectedMailId.Value.HasValue && store.Mails.Count > 0)
            {
                selectedMailId.Value = store.Mails[0].MailId;
            }

            StateChanged?.Invoke();
        }

        public override void Dispose()
        {
            store.MailsChanged -= OnMailsChanged;
            selectedMailId.Dispose();
            isLoading.Dispose();
            base.Dispose();
        }
    }
}
