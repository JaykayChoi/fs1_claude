using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Models;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
using CoGuild = FS1.Network.Guild;

namespace FS1.ViewModels.Guild
{
    // Guild HUD ViewModel — the AuctionHudViewModel twin. Guild is STORE-LESS (there is no
    // IGuildStore; the guild L2C events have no subscriber), so this VM holds its own state slices
    // and reloads via the IGuildBackend reads. The View subscribes to the plain `event Action`
    // signals and repaints; all state lives here, no UI Toolkit types leak in.
    //
    // SF-3 reality: in localbackend (Steam single-player) the social graph is online-only, so
    // members/applicants/notices/browse come back empty and the caller is the solo master. The View
    // renders designed empty states for that; this VM just forwards whatever the backend returns.
    public sealed class GuildHudViewModel : IDisposable
    {
        private readonly IGuildBackend guildBackend;
        private readonly IItemStore itemStore;
        private readonly ICmsProvider cms;
        private readonly AccountStore accountStore;

        // --- state slices (server truth mirrored locally; there is no Store) ---
        private CoGuild guild;                     // the caller's own guild (default = not in a guild)
        private bool hasGuild;
        private EGuildRole viewerRole;
        private readonly List<GuildMember> members = new List<GuildMember>();
        private readonly List<GuildItem> vault = new List<GuildItem>();
        private readonly List<GuildApplicant> applicants = new List<GuildApplicant>();
        private readonly List<GuildNotice> notices = new List<GuildNotice>();
        // Reused buffer for the vault's "내 보관함" column — the player's depositable inventory.
        private readonly List<Item> depositables = new List<Item>();

        // --- repaint signals (View subscribes; VM raises after each load/mutation) ---
        public event Action GuildChanged;      // guild info + membership state
        public event Action MembersChanged;
        public event Action VaultChanged;
        public event Action ApplicantsChanged;
        public event Action NoticesChanged;
        public event Action<string> Toast;     // transient user feedback

        public GuildHudViewModel(
            IGuildBackend guildBackend,
            IItemStore itemStore,
            ICmsProvider cms,
            AccountStore accountStore)
        {
            this.guildBackend = guildBackend;
            this.itemStore = itemStore;
            this.cms = cms;
            this.accountStore = accountStore;
            // The vault tab shows the player's own inventory ("내 보관함") beside the guild vault, so a
            // change to the inventory (e.g. after a deposit/withdraw ItemDiff) must repaint the vault.
            itemStore.ItemsChanged += OnInventoryChanged;
        }

        private void OnInventoryChanged()
        {
            VaultChanged?.Invoke();
        }

        // --- read-only getters for the View ---
        public bool HasGuild => hasGuild;
        public CoGuild Guild => guild;
        public EGuildRole ViewerRole => viewerRole;
        public bool IsManager => viewerRole == EGuildRole.Master || viewerRole == EGuildRole.Vice;
        public bool IsMaster => viewerRole == EGuildRole.Master;
        public IReadOnlyList<GuildMember> Members => members;
        public IReadOnlyList<GuildItem> Vault => vault;
        public IReadOnlyList<GuildApplicant> Applicants => applicants;
        public IReadOnlyList<GuildNotice> Notices => notices;

        // The player's depositable inventory for the vault's "내 보관함" column: stackable goods only,
        // mirroring the deposit backend's gate (no Money, no unique/instanced items — those can never
        // occupy a guild_items slot). A fresh snapshot each call (cheap; the inventory is small).
        public IReadOnlyList<Item> DepositableItems
        {
            get
            {
                depositables.Clear();
                IReadOnlyList<Item> inv = itemStore.Items;
                for (int i = 0; i < inv.Count; i++)
                {
                    Item it = inv[i];
                    if (it.Amount <= 0)
                    {
                        continue;
                    }
                    CmsItemRow row = cms.GetItem(it.No);
                    if (row == null || row.ItemType == EItemType.Money || ItemTypeEx.IsUniqueType(row.ItemType))
                    {
                        continue;
                    }
                    depositables.Add(it);
                }
                return depositables;
            }
        }

        // Caps derived from the current guild level via CMS GuildLevel (member/vice/storage).
        public int MemberCap => cms.GetGuildLevel(GuildLevel)?.MaxMembers ?? 0;
        public int ViceCap => cms.GetGuildLevel(GuildLevel)?.MaxVices ?? 0;
        public int StorageCap => cms.GetGuildLevel(GuildLevel)?.MaxStorageSlots ?? 0;

        // The caller's own user id — the View uses it to suppress the manage menu on the
        // viewer's own member row.
        public UserId SelfUserId => accountStore.UserId;

        // Level is DERIVED from exp (always 1 this build — no guild-exp source). Mirrors
        // wguild.CalcLevel / LocalGuildWorld.CalcLevel over the GuildLevel CMS RequiredTotalExp
        // thresholds: the highest row whose threshold is still <= exp, floor 1. Public so the
        // View can show "Lv.N" without re-deriving it.
        public int GuildLevel => CalcGuildLevel(guild?.Exp ?? 0);

        private int CalcGuildLevel(long exp)
        {
            int level = 1;
            long bestExp = -1;
            foreach (CmsGuildLevelRow row in cms.GetAllGuildLevelRows())
            {
                if (row == null)
                {
                    continue;
                }
                long req = row.RequiredTotalExp;
                if (req <= exp && req > bestExp)
                {
                    bestExp = req;
                    level = row.No;
                }
            }
            return level;
        }

        // Load the caller's guild + members + vault (the status-open path, mirror AuctionHudViewModel).
        public async UniTask LoadAsync()
        {
            UserId selfUserId = accountStore.UserId;
            NetworkResponse<GuildStatus> status = await guildBackend.GetGuildStatusAsync();
            // co.Guild is a class: the localbackend leaves Data.Guild null when the caller has no
            // guild (SF-3 / no-guild signal), while the remote returns a zero-GuildId Guild. Null-
            // check Guild before dereferencing so both "no guild" shapes resolve to hasGuild=false.
            hasGuild = status.IsSuccess && status.Data != null
                && status.Data.Guild != null && status.Data.Guild.GuildId.Value != 0;
            if (hasGuild)
            {
                guild = status.Data.Guild;
                members.Clear();
                if (status.Data.Members != null)
                {
                    members.AddRange(status.Data.Members);
                }
                viewerRole = RoleOf(selfUserId);
                await LoadVaultAsync();
            }
            else
            {
                guild = default;
                members.Clear();
                vault.Clear();
                viewerRole = EGuildRole.Member;
            }
            GuildChanged?.Invoke();
            MembersChanged?.Invoke();
        }

        public async UniTask LoadVaultAsync()
        {
            NetworkResponse<GuildStorageGet> resp = await guildBackend.StorageGetAsync();
            vault.Clear();
            if (resp.IsSuccess && resp.Data?.Items != null)
            {
                vault.AddRange(resp.Data.Items);
            }
            VaultChanged?.Invoke();
        }

        public async UniTask LoadApplicantsAsync()
        {
            if (!hasGuild)
            {
                return;
            }
            NetworkResponse<GuildApplicants> resp = await guildBackend.GetApplicantsAsync(guild.GuildId);
            applicants.Clear();
            if (resp.IsSuccess && resp.Data?.Applicants != null)
            {
                applicants.AddRange(resp.Data.Applicants);
            }
            ApplicantsChanged?.Invoke();
        }

        public async UniTask LoadNoticesAsync()
        {
            if (!hasGuild)
            {
                return;
            }
            NetworkResponse<GuildNoticesGet> resp = await guildBackend.GetNoticesAsync();
            notices.Clear();
            if (resp.IsSuccess && resp.Data?.Notices != null)
            {
                notices.AddRange(resp.Data.Notices);
            }
            NoticesChanged?.Invoke();
            // Mark-read is fire-and-forget: the feed is per-guild shared (server) / empty (localbackend).
            guildBackend.MarkNoticesReadAsync().Forget();
        }

        // --- mutations (reload the affected slice on success; toast the reason on failure) ---
        // Browse / search / join / create live on GuildJoinPopupViewModel now (the no-guild flow
        // moved out of the HUD into GuildJoinPopupView); this HUD VM is in-guild-only.

        public async UniTask SetNoticeAsync(string notice)
        {
            NetworkResponse<GuildSetNotice> resp = await guildBackend.SetNoticeAsync(notice);
            if (resp.IsSuccess && resp.Data != null)
            {
                guild = resp.Data.Guild;
                GuildChanged?.Invoke();
                Toast?.Invoke(L("Loc_Guild_Toast_NoticeUpdated", "공지를 수정했습니다"));
            }
        }

        public async UniTask SetEmblemAsync(int emblemNo)
        {
            NetworkResponse<GuildSetEmblem> resp = await guildBackend.SetEmblemAsync(emblemNo);
            if (resp.IsSuccess && resp.Data != null)
            {
                guild = resp.Data.Guild;
                GuildChanged?.Invoke();
                Toast?.Invoke(L("Loc_Guild_Toast_EmblemChanged", "엠블럼을 변경했습니다"));
            }
        }

        public async UniTask ApproveAsync(UserId userId)
        {
            NetworkResponse<GuildApprove> resp = await guildBackend.ApproveApplicantAsync(guild.GuildId, userId);
            if (resp.IsSuccess)
            {
                await LoadAsync();
                await LoadApplicantsAsync();
            }
        }

        public async UniTask RejectAsync(UserId userId)
        {
            NetworkResponse<GuildReject> resp = await guildBackend.RejectApplicantAsync(guild.GuildId, userId);
            if (resp.IsSuccess)
            {
                await LoadApplicantsAsync();
            }
        }

        public async UniTask KickAsync(UserId userId)
        {
            NetworkResponse<GuildKick> resp = await guildBackend.KickMemberAsync(userId);
            if (resp.IsSuccess)
            {
                await LoadAsync();
            }
        }

        public async UniTask AppointViceAsync(UserId userId)
        {
            NetworkResponse<GuildAppointVice> resp = await guildBackend.AppointViceAsync(userId);
            if (resp.IsSuccess)
            {
                await LoadAsync();
            }
        }

        public async UniTask RemoveViceAsync(UserId userId)
        {
            NetworkResponse<GuildRemoveVice> resp = await guildBackend.RemoveViceAsync(userId);
            if (resp.IsSuccess)
            {
                await LoadAsync();
            }
        }

        public async UniTask TransferMasterAsync(UserId userId)
        {
            NetworkResponse<GuildTransferMaster> resp = await guildBackend.TransferMasterAsync(userId);
            if (resp.IsSuccess)
            {
                await LoadAsync();
            }
        }

        public async UniTask LeaveAsync()
        {
            NetworkResponse<GuildLeave> resp = await guildBackend.LeaveGuildAsync();
            if (resp.IsSuccess)
            {
                await LoadAsync();
                Toast?.Invoke(L("Loc_Guild_Toast_Left", "길드에서 탈퇴했습니다"));
            }
        }

        public async UniTask DisbandAsync()
        {
            NetworkResponse<GuildDisband> resp = await guildBackend.DisbandGuildAsync();
            if (resp.IsSuccess)
            {
                await LoadAsync();
                Toast?.Invoke(L("Loc_Guild_Toast_Disbanded", "길드를 해산했습니다"));
            }
        }

        public async UniTask DepositAsync(ItemNo itemNo, long amount)
        {
            NetworkResponse<GuildStorageDeposit> resp = await guildBackend.StorageDepositAsync(itemNo, amount);
            if (resp.IsSuccess)
            {
                await LoadVaultAsync();
            }
        }

        public async UniTask WithdrawAsync(ItemNo itemNo, long amount)
        {
            NetworkResponse<GuildStorageWithdraw> resp = await guildBackend.StorageWithdrawAsync(itemNo, amount);
            if (resp.IsSuccess)
            {
                await LoadVaultAsync();
            }
        }

        // Max amount depositable from the player's inventory into the guild vault: the player's
        // owned amount, or 0 if the item is not already stored AND the vault is at its distinct-slot
        // cap (a new item_no would need a free slot). Mirrors the deposit backend's slot gate so the
        // move popup never offers a doomed quantity (the backend stays authoritative regardless).
        public long MaxDeposit(ItemNo itemNo)
        {
            long owned = 0;
            IReadOnlyList<Item> inv = itemStore.Items;
            for (int i = 0; i < inv.Count; i++)
            {
                if (inv[i].No.Value == itemNo.Value)
                {
                    owned = inv[i].Amount;
                    break;
                }
            }
            if (owned <= 0)
            {
                return 0;
            }
            bool alreadyStored = false;
            for (int i = 0; i < vault.Count; i++)
            {
                if (vault[i].ItemNo.Value == itemNo.Value)
                {
                    alreadyStored = true;
                    break;
                }
            }
            if (!alreadyStored && vault.Count >= StorageCap)
            {
                return 0;
            }
            return owned;
        }

        // Max amount withdrawable from the guild vault into the player's inventory: the vault's
        // stored amount of that item (0 if it is not in the vault).
        public long MaxWithdraw(ItemNo itemNo)
        {
            for (int i = 0; i < vault.Count; i++)
            {
                if (vault[i].ItemNo.Value == itemNo.Value)
                {
                    return vault[i].Amount;
                }
            }
            return 0;
        }

        // Localized toast text via the CommonUI code-driven message table (LOCALIZATION.md B2);
        // returns the Korean fallback when the key is missing.
        private static string L(string key, string fallback) => CmsLocalization.Get("CommonUI", key, fallback);

        private EGuildRole RoleOf(UserId userId)
        {
            for (int i = 0; i < members.Count; i++)
            {
                if (members[i].UserId.Value == userId.Value)
                {
                    return members[i].Role;
                }
            }
            return EGuildRole.Member;
        }

        public void Dispose()
        {
            if (itemStore != null)
            {
                itemStore.ItemsChanged -= OnInventoryChanged;
            }
            GuildChanged = null;
            MembersChanged = null;
            VaultChanged = null;
            ApplicantsChanged = null;
            NoticesChanged = null;
            Toast = null;
        }
    }
}
