using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Base;
using FS1.Core.Navigation;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Clients;
using FS1.Backend;
using FS1.Factories;
using FS1.Views.Storage;

namespace FS1.ViewModels.Main
{
    public sealed class MainViewModel : ViewModelBase
    {
        private readonly NetworkEventBus eventBus;
        private readonly IFacilityBackend facilityBackend;
        private readonly IBottomTrayService bottomTrayService;
        private readonly IReadOnlyBottomTrayState bottomTrayState;
        private readonly IFacilityStore facilityStore;
        private readonly IItemStore itemStore;
        private readonly IMailHudService mailHudService;
        private readonly IOceanRedDotTracker oceanRedDotTracker;
        private readonly IReadOnlyQuestHudSectionState questHudSectionState;
        private readonly IReadOnlyGameplayInputBlockState inputBlockState;

        // Quest section dependencies. ICmsProvider/ITrackStore/ITrackBackend/IItemIconService
        // are new ctor args; VContainer reflection-constructs MainViewModel so they auto-resolve
        // (all registered in ProjectLifetimeScope) with no MainView/composition-root edit.
        private readonly ICmsProvider cmsProvider;
        private readonly ITrackStore trackStore;
        private readonly ITrackBackend trackBackend;
        private readonly IItemIconService iconService;
        // Opens the reward-acquired (보상 획득) popup at the moment a main-quest reward is
        // claimed. Auto-resolves via VContainer (registered in ProjectLifetimeScope).
        private readonly FS1.Factories.RewardPopupFactory rewardPopupFactory;
        // Gate that holds back the next quest's start dialogue while the reward popup is up.
        // Set true BEFORE the claim await (the quest advances synchronously inside it, firing
        // MainQuestFlowService's gate before the popup opens) when the claim has rewards;
        // cleared by RewardPopupView on close, or here if the claim fails (popup never opens).
        private readonly IRewardPresentationState rewardPresentationState;

        // Opens the warehouse (창고) popup from the top-right HUD button. Generic
        // parameterless factory (Chat precedent); the popup re-reads live stores on open.
        // This is the first PopupFactory<T> injected into MainViewModel — a VM→View type
        // reference through the factory generic, no logic coupling.
        private readonly PopupFactory<StoragePopupView> storagePopupFactory;

        // Per-render cancellation for the async reward-icon loads. A rapid quest advance
        // cancels the in-flight load before it can assign a stale QuestRewards value.
        private CancellationTokenSource rewardCts;

        // VM-lifetime token: cancels the post-claim 0.5s delay if the VM is disposed
        // mid-sequence so the continuation never writes to disposed ReactiveProperties.
        private readonly CancellationTokenSource lifetimeCts = new CancellationTokenSource();

        // The quest whose reward chips are currently loaded. Reward icons depend only on the
        // quest row, so they are reloaded only when the quest No changes — not on every
        // item/facility tick that re-renders progress for current-state quests.
        private int lastRewardedQuestNo = -1;

        // Claim sequencing. While true, OnMainQuestChanged recomputes-but-does-not-push
        // (the reward publish fires synchronously inside the claim await, advancing the
        // quest before the claim animation finishes). Cleared 0.5s after the View reports
        // the animation done, or on AbortClaimSequence (View teardown self-heal).
        private bool suppressRenderUntilClaimAnimDone;

        public ReactiveProperty<bool> IsMenuOpen { get; } = new ReactiveProperty<bool>(false);
        public ReactiveProperty<string> PlayerName { get; } = new ReactiveProperty<string>("Captain");
        public ReactiveProperty<float> XpProgress { get; } = new ReactiveProperty<float>(0f);
        public ReactiveProperty<string> QuestDesc { get; } = new ReactiveProperty<string>("퀘스트를 수락하세요.");
        public ReactiveProperty<string> QuestSub { get; } = new ReactiveProperty<string>("");

        // Quest progress bar fill ratio in [0,1] and the "current/target" ratio label.
        public ReactiveProperty<float> QuestProgress { get; } = new ReactiveProperty<float>(0f);
        public ReactiveProperty<string> QuestProgressRatio { get; } = new ReactiveProperty<string>("0/0");

        // Resolved reward chips (icon already loaded by the VM; the View only renders).
        public ReactiveProperty<IReadOnlyList<QuestRewardVm>> QuestRewards { get; }
            = new ReactiveProperty<IReadOnlyList<QuestRewardVm>>(new List<QuestRewardVm>());

        // Drives the View's state swaps (in-progress / completable / claiming / terminal)
        // without the View re-deriving completion logic.
        public ReactiveProperty<EQuestPhase> QuestPhase { get; }
            = new ReactiveProperty<EQuestPhase>(EQuestPhase.InProgress);

        public IReadOnlyReactiveProperty<bool> IsBottomTrayOpen => bottomTrayState.IsOpen;
        public IReadOnlyReactiveProperty<BottomTrayMode> Mode => bottomTrayState.Mode;

        // Pure delegation: the quest section's force-hidden flag is owned by the Application
        // State (QuestHudSectionState) and written by MainQuestFlowService during the MQ1 No.1
        // pre-dialogue window. HudHeaderSection subscribes to toggle the quest region.
        public IReadOnlyReactiveProperty<bool> IsQuestSectionHidden => questHudSectionState.IsHidden;

        // Pure delegation: the aggregated shortcut lock (multi-key — set by DialogueService while
        // a dialogue is open, BuildPlacementService during placement, and the MQ1 cinematic
        // runner). MainView.Update reads it to make the ESC/back-button chain inert — this is the
        // shortcut surface the writers intend to lock.
        public IReadOnlyReactiveProperty<bool> IsShortcutBlocked => inputBlockState.IsShortcutBlocked;

        // RedDot badge on the OceanButton: fleet parked within enter distance
        // of a non-homestead port. Pure delegation — the derivation lives in
        // OceanRedDotTracker; NavButtonsSection just toggles a class on this.
        public IReadOnlyReactiveProperty<bool> IsOceanRedDotVisible => oceanRedDotTracker.IsRedDotVisible;

        private readonly ReactiveProperty<int> storageVersion = new ReactiveProperty<int>(0);
        public IReadOnlyReactiveProperty<int> StorageVersion => storageVersion;

        public ReactiveProperty<bool> IsExpandRowOpen { get; } = new ReactiveProperty<bool>(false);

        public void RestoreBottomTrayOpen(bool isOpen, BottomTrayMode mode, int categoryIndex)
        {
            string activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            if (mode == BottomTrayMode.PortList && activeScene != SceneNames.Ocean)
            {
                bottomTrayService.Close();
                return;
            }
            if (mode == BottomTrayMode.Build && activeScene != SceneNames.Homestead)
            {
                bottomTrayService.Close();
                return;
            }

            if (isOpen)
            {
                if (mode == BottomTrayMode.Build)
                {
                    bottomTrayService.OpenBuild();
                }
                else
                {
                    bottomTrayService.OpenPortList();
                }
            }
            else
            {
                bottomTrayService.Close();
            }
        }

        public MainViewModel(
            NetworkEventBus eventBus, IFacilityBackend facilityBackend,
            IBottomTrayService bottomTrayService,
            IReadOnlyBottomTrayState bottomTrayState,
            IFacilityStore facilityStore,
            IItemStore itemStore,
            IMailHudService mailHudService,
            IOceanRedDotTracker oceanRedDotTracker,
            ICmsProvider cmsProvider,
            ITrackStore trackStore,
            ITrackBackend trackBackend,
            IItemIconService iconService,
            PopupFactory<StoragePopupView> storagePopupFactory,
            FS1.Factories.RewardPopupFactory rewardPopupFactory,
            IRewardPresentationState rewardPresentationState,
            IReadOnlyQuestHudSectionState questHudSectionState,
            IReadOnlyGameplayInputBlockState inputBlockState)
        {
            this.eventBus = eventBus;
            this.facilityBackend = facilityBackend;
            this.bottomTrayService = bottomTrayService;
            this.bottomTrayState = bottomTrayState;
            this.facilityStore = facilityStore;
            this.itemStore = itemStore;
            this.mailHudService = mailHudService;
            this.oceanRedDotTracker = oceanRedDotTracker;
            this.questHudSectionState = questHudSectionState;
            this.inputBlockState = inputBlockState;
            this.cmsProvider = cmsProvider;
            this.trackStore = trackStore;
            this.trackBackend = trackBackend;
            this.iconService = iconService;
            this.storagePopupFactory = storagePopupFactory;
            this.rewardPopupFactory = rewardPopupFactory;
            this.rewardPresentationState = rewardPresentationState;
            facilityStore.FacilityUpdated += OnFacilityUpdated;

            // Quest UI is driven by the track cache. Subscribe to both events: Loaded
            // (full TrackStatus snapshot, post-login / re-query) and MainQuestChanged
            // (accept / reward advance). OnMainQuestChanged recomputes from the current
            // trackStore.MainQuest each time, so the offline double-fire (Loaded +
            // MainQuestChanged off one snapshot) is idempotent and harmless.
            trackStore.MainQuestChanged += OnMainQuestChanged;
            trackStore.Loaded += OnMainQuestChanged;

            // Current-state quests read progress from the item / facility caches, which change
            // WITHOUT firing a TrackStore event. Subscribe so the quest UI reflects inventory and
            // facility placement live. These handlers re-render ONLY when the active quest is the
            // matching current-state type (HasItem ← items, PlaceFacility ← facilities), so an
            // accumulating / PlayTrack quest does not pay a recompute on every unrelated tick.
            itemStore.ItemsChanged += OnInventoryChanged;

            if (trackStore.MainQuest != null)
            {
                OnMainQuestChanged();
            }
        }

        // Posts facility/buy and returns the new FacilityId on success.
        // Material consumption + facility cache update happen in their stores
        // through ItemDiffEvent / L2C.FacilityBuy subscriptions before this UniTask
        // resolves (eventBus.Publish is synchronous), so the caller may use the
        // returned id immediately for placement.
        public async UniTask<FacilityId?> BuyFacilityAsync(FacilityNo facilityNo)
        {
            var response = await facilityBackend.BuyAsync(facilityNo);
            if (!response.IsSuccess || response.Data?.Facility == null)
            {
                return null;
            }
            return response.Data.Facility.Id;
        }

        private void OnFacilityUpdated()
        {
            storageVersion.Value++;
            // Only a PlaceFacility quest's progress comes from the facility list — re-render
            // just for that type so other quest types skip this tick.
            if (CurrentQuestTrackingType() == ETrackingType.PlaceFacility)
            {
                OnMainQuestChanged();
            }
        }

        private void OnInventoryChanged()
        {
            // Only a HasItem quest reads live inventory — accumulating progress comes from the
            // TrackStore (server), and PlayTrack from PlayTracks, so neither needs an item tick.
            if (CurrentQuestTrackingType() == ETrackingType.HasItem)
            {
                OnMainQuestChanged();
            }
        }

        // The active main quest's tracking type, or null when there is no active quest or it is
        // UsePlayTrack (whose progress is read from PlayTracks via TrackStore events, not the
        // item / facility caches). Used to skip current-state re-renders for unaffected types.
        private ETrackingType? CurrentQuestTrackingType()
        {
            MainQuest mq = trackStore.MainQuest;
            if (mq == null)
            {
                return null;
            }
            CmsMainQuestRow row = cmsProvider.GetMainQuest(mq.No);
            if (row == null || row.UsePlayTrack)
            {
                return null;
            }
            return row.TrackingType;
        }

        // Recompute the quest section from the current track cache + CMS row and push the
        // presentation ReactiveProperties. Idempotent: always reads the live
        // trackStore.MainQuest and never accumulates, so a duplicate/double-fire event
        // (offline reward publishes a full TrackStatus, firing Loaded + MainQuestChanged
        // off one snapshot) is harmless.
        private void OnMainQuestChanged()
        {
            // During a claim (suppress set BEFORE the reward await), the synchronous reward
            // publish lands here with the quest already advanced. Do NOT push the visible
            // state yet — the next quest is revealed 0.5s after the claim animation
            // (ShowNextQuestAfterDelayAsync). The eventual render recomputes from the live
            // trackStore.MainQuest, so nothing needs to be stashed explicitly.
            if (suppressRenderUntilClaimAnimDone)
            {
                return;
            }

            MainQuest mq = trackStore.MainQuest;
            if (mq == null)
            {
                // Pre-login / pre-first-status window: keep the placeholder desc, empty bar.
                QuestProgressRatio.Value = "0/0";
                QuestProgress.Value = 0f;
                QuestPhase.Value = EQuestPhase.InProgress;
                QuestRewards.Value = new List<QuestRewardVm>();
                lastRewardedQuestNo = -1;
                return;
            }

            CmsMainQuestRow row = cmsProvider.GetMainQuest(mq.No);
            if (row == null)
            {
                return;
            }

            QuestDesc.Value = row.Desc;

            int target = row.QuestCount;
            int current = ComputeCurrent(mq, row);

            // Completion is count-vs-target (and inventory/PlayTrack for those types),
            // NEVER mq.State: a main quest's State only ever derives to Ready/InProgress
            // server-side, so a State==Complete gate would be unsatisfiable and the claim
            // flow would never appear. Rewarded == true is terminal (all quests done; the
            // section stays on the last quest with no advance — shown as fully complete).
            if (mq.Rewarded)
            {
                QuestPhase.Value = EQuestPhase.Terminal;
                // All quests done: show the last quest as a full, complete bar.
                QuestProgressRatio.Value = $"{target}/{target}";
                QuestProgress.Value = 1f;
            }
            else
            {
                QuestProgressRatio.Value = $"{UnityEngine.Mathf.Min(current, target)}/{target}";
                QuestProgress.Value = target > 0
                    ? UnityEngine.Mathf.Clamp01(current / (float)target)
                    : 0f;
                QuestPhase.Value = current >= target
                    ? EQuestPhase.Completable
                    : EQuestPhase.InProgress;
            }

            // Reward chips depend only on the quest row — reload them only when the quest
            // actually changes, not on every item/facility tick re-rendering current-state progress.
            int questNo = mq.No.Value;
            if (questNo != lastRewardedQuestNo)
            {
                lastRewardedQuestNo = questNo;
                LoadRewardsAsync(row).Forget();
            }
        }

        // Progress numerator per tracking type. Inlines the server's post-flip
        // whitelist-false default (go/cms/support_track.go IsAccumulatingTrackingType
        // returns true by default): GetItem AND every not-yet-implemented tracking type
        // are accumulating and read MainQuest.Count; only UsePlayTrack / HasItem /
        // Production are special-cased. Must NOT use a `== GetItem` accumulating branch —
        // that would route unimplemented types to 0 and break their progress display.
        private int ComputeCurrent(MainQuest mq, CmsMainQuestRow row)
        {
            if (row.UsePlayTrack)
            {
                string key = $"{(int)row.TrackingType}:{row.ConditionValue1}:{row.ConditionValue2}";
                foreach (PlayTrack pt in trackStore.PlayTracks)
                {
                    if (pt.Key == key)
                    {
                        return pt.Value;
                    }
                }
                return 0;
            }

            if (row.TrackingType == ETrackingType.HasItem)
            {
                // Current-state: server keeps Count == 0; read live inventory instead.
                return (int)itemStore.GetItemAmount(new ItemNo(row.ConditionValue1));
            }

            if (row.TrackingType == ETrackingType.PlaceFacility)
            {
                // Current-state: count the user's PLACED (state >= Placed) facilities whose
                // facility_no matches ConditionValue1 — mirrors the server's PlaceFacility
                // completion check (server keeps Count == 0 for this type).
                int placed = 0;
                foreach (Facility f in facilityStore.Facilities)
                {
                    if (f.No.Value == row.ConditionValue1 && f.State >= EFacilityState.Placed)
                    {
                        placed++;
                    }
                }
                return placed;
            }

            if (row.TrackingType == ETrackingType.Production)
            {
                // Production tracking is a server stub (always incomplete) — show 0.
                return 0;
            }

            // Accumulating: GetItem + all unimplemented tracking types use the stored count.
            return mq.Count;
        }

        // Load reward icons for the current quest. Reward Texture2Ds are owned by
        // IItemIconService's Addressables handle cache (shared with TopBar / Mail), so the
        // VM holds references but NEVER destroys them. Per-render cleanup = drop the
        // previous list + cancel the prior in-flight load via the CTS, so a rapid advance
        // cannot assign a stale set.
        private async UniTaskVoid LoadRewardsAsync(CmsMainQuestRow row)
        {
            rewardCts?.Cancel();
            rewardCts?.Dispose();
            rewardCts = new CancellationTokenSource();
            CancellationToken ct = rewardCts.Token;

            var rewards = new List<QuestRewardVm>();
            if (row.RewardItemNosRows != null)
            {
                for (int i = 0; i < row.RewardItemNosRows.Count; i++)
                {
                    CmsItemRow itemRow = row.RewardItemNosRows[i];
                    if (itemRow == null)
                    {
                        continue;
                    }

                    int amount = (row.RewardItemAmounts != null && i < row.RewardItemAmounts.Count)
                        ? row.RewardItemAmounts[i]
                        : 0;

                    UnityEngine.Texture2D icon;
                    try
                    {
                        icon = await iconService.LoadIconAsync(itemRow.Image, ct);
                    }
                    catch (System.OperationCanceledException)
                    {
                        // A newer render superseded this load — drop it.
                        return;
                    }

                    if (ct.IsCancellationRequested)
                    {
                        return;
                    }

                    rewards.Add(new QuestRewardVm(icon, amount, itemRow.ItemGrade));
                }
            }

            if (ct.IsCancellationRequested)
            {
                return;
            }

            QuestRewards.Value = rewards;
        }

        // Claim the current (completable) main quest. Returns true on success so the View
        // can play the claim animation, then call OnClaimAnimationFinished to time the
        // 0.5s next-quest reveal. The caller (View) only invokes this when QuestPhase is
        // Completable, so no completion re-check is needed here.
        public async UniTask<bool> ClaimMainQuestAsync()
        {
            // Set suppression BEFORE the await: the reward response publishes its status
            // SYNCHRONOUSLY inside RewardMainQuestAsync (offline publishes a full
            // TrackStatus → Loaded + MainQuestChanged), so the advance event fires during
            // the await. If the flag were set after, the next quest would snap in before
            // the claim animation, breaking the 0.5s sequencing.
            suppressRenderUntilClaimAnimDone = true;
            QuestPhase.Value = EQuestPhase.Claiming;

            // Capture the rewards of the quest being claimed BEFORE the await: the reward
            // response advances the quest SYNCHRONOUSLY inside RewardMainQuestAsync, so
            // reading the quest row afterward would resolve the NEXT quest's rewards.
            List<FS1.Views.Reward.RewardEntry> rewardEntries = BuildClaimedRewardEntries();

            // Defer the next quest's start dialogue until the reward popup is dismissed — but
            // ONLY when there are rewards to show (an empty list opens no popup, so deferring
            // would strand the gate). Set BEFORE the await: the quest advances synchronously
            // inside RewardMainQuestAsync, so MainQuestFlowService's gate fires during it.
            // Cleared by RewardPopupView on close, or in the failure path below.
            bool hasReward = rewardEntries.Count > 0;
            if (hasReward)
            {
                rewardPresentationState.SetPresenting(true);
            }

            bool claimed = false;
            try
            {
                NetworkResponse<FS1.Network.L2C.TrackMainQuestReward> resp =
                    await trackBackend.RewardMainQuestAsync();
                claimed = resp.IsSuccess;
                if (claimed)
                {
                    // Show the reward-acquired popup at the moment items are granted.
                    rewardPopupFactory.Open(rewardEntries);
                }
                return claimed;
            }
            finally
            {
                // Any non-success exit — rejected, cancelled, OR any thrown exception — MUST
                // clear suppression and restore the visible state. Otherwise OnMainQuestChanged
                // early-returns forever and the quest section freezes for the session: the HUD
                // is DontDestroyOnLoad, so Teardown/AbortClaimSequence only runs at session end
                // and cannot heal a mid-session stuck flag. On a thrown exception the flag is
                // cleared here before it propagates out of the fire-and-forget caller.
                if (!claimed)
                {
                    suppressRenderUntilClaimAnimDone = false;
                    OnMainQuestChanged();
                    // The reward popup never opened, so it can't clear the gate it would
                    // normally own — release it here so the next quest's start dialogue
                    // (deferred when we set this true above) is not stranded.
                    if (hasReward)
                    {
                        rewardPresentationState.SetPresenting(false);
                    }
                }
            }
        }

        // Build the reward-popup entries for the CURRENT (about-to-be-claimed) main quest.
        // Mirrors LoadRewardsAsync's row read but produces display-ready RewardEntry values
        // (icon address resolved lazily by the popup, not a pre-loaded Texture2D). Returns
        // an empty list when there is no quest / row / rewards.
        private List<FS1.Views.Reward.RewardEntry> BuildClaimedRewardEntries()
        {
            var entries = new List<FS1.Views.Reward.RewardEntry>();
            FS1.Network.MainQuest mq = trackStore.MainQuest;
            if (mq == null)
            {
                return entries;
            }
            CmsMainQuestRow row = cmsProvider.GetMainQuest(mq.No);
            if (row?.RewardItemNosRows == null)
            {
                return entries;
            }
            for (int i = 0; i < row.RewardItemNosRows.Count; i++)
            {
                CmsItemRow itemRow = row.RewardItemNosRows[i];
                if (itemRow == null)
                {
                    continue;
                }
                long amount = (row.RewardItemAmounts != null && i < row.RewardItemAmounts.Count)
                    ? row.RewardItemAmounts[i]
                    : 0;
                entries.Add(new FS1.Views.Reward.RewardEntry(
                    itemRow.Image, itemRow.Name, itemRow.ItemGrade, amount));
            }
            return entries;
        }

        // Called by the View once the claim animation has fully played. Reveals the next
        // quest 0.5s later (AC5), then clears suppression and renders the advanced state.
        public void OnClaimAnimationFinished()
        {
            ShowNextQuestAfterDelayAsync().Forget();
        }

        private async UniTaskVoid ShowNextQuestAfterDelayAsync()
        {
            try
            {
                await UniTask.Delay(500, cancellationToken: lifetimeCts.Token);
            }
            catch (System.OperationCanceledException)
            {
                return;
            }
            catch (System.ObjectDisposedException)
            {
                // VM disposed mid-delay (lifetimeCts disposed) — nothing left to render.
                return;
            }

            suppressRenderUntilClaimAnimDone = false;
            OnMainQuestChanged();
        }

        // Self-heal (View teardown mid-claim — HUD hidden / scene swap before the
        // animation-finished callback). Clear suppression so the section can never freeze
        // for the session; the next status load / HUD show recomputes from current state.
        public void AbortClaimSequence()
        {
            suppressRenderUntilClaimAnimDone = false;
        }

        public IReadOnlyList<Facility> Facilities => facilityStore.Facilities;

        public bool HasEnoughMaterials(CmsFacilityRow facility) => itemStore.HasEnoughMaterials(facility);

        public void ToggleMenu()
        {
            IsMenuOpen.Value = !IsMenuOpen.Value;
        }

        public void OnUnfoldClicked()
        {
            IsExpandRowOpen.Value = !IsExpandRowOpen.Value;
        }

        public void OnEventClicked()
        {
        }

        public void OnMailClicked()
        {
            mailHudService.Open();
        }

        public void OnStorageClicked()
        {
            storagePopupFactory.Open();
        }

        // "모두 획득" (harvest-all): collect EVERY eligible facility's settled output in one
        // call, then show the aggregate grant in the reward popup. Eligibility + what-actually-
        // fit are authority (server / offline) decisions, so the client never pre-judges:
        // - On success it maps each granted co.Item in the response ItemDiff to a RewardEntry
        //   (icon / name / grade / type / description resolved from CMS exactly as
        //   StoragePopupViewModel does) and opens the popup. An empty mapped list opens nothing.
        // - On error it does NOT open the popup. Both the nothing-to-collect and storage-full
        //   rejects are EErrorHandle.Toast codes, so ServerErrorService already auto-toasts the
        //   reason (US-006) — this method must not toast again or it would double-toast.
        // The facility-state delta in the response is ingested by FacilityStore via the
        // published L2C event (RemoteFacilityBackend bridges it); we never mutate a Store here.
        public async UniTask OnHarvestAllClicked()
        {
            NetworkResponse<FS1.Network.L2C.FacilityGetAllProducedItems> resp =
                await facilityBackend.GetAllProducedItemsAsync();
            if (!resp.IsSuccess || resp.Data == null)
            {
                return;
            }

            List<FS1.Views.Reward.RewardEntry> entries = BuildHarvestRewardEntries(resp.Data.ItemDiff);
            if (entries.Count == 0)
            {
                return;
            }
            rewardPopupFactory.Open(entries);
        }

        // Map the harvest-all aggregated ItemDiff (granted co.Item rows) to reward-popup
        // entries. Mirrors StoragePopupViewModel's CMS resolution (icon address / localized
        // name / grade / category type text / tooltip description). Rows whose CMS item is
        // missing, or with a non-positive amount, are skipped defensively.
        private List<FS1.Views.Reward.RewardEntry> BuildHarvestRewardEntries(
            List<FS1.Network.Item> itemDiff)
        {
            var entries = new List<FS1.Views.Reward.RewardEntry>();
            if (itemDiff == null)
            {
                return entries;
            }
            foreach (FS1.Network.Item item in itemDiff)
            {
                if (item == null || item.Amount == null || item.Amount.Value <= 0)
                {
                    continue;
                }
                CmsItemRow row = cmsProvider.GetItem(item.No);
                if (row == null)
                {
                    continue;
                }
                string typeText = CmsEx.GetLocalizedEnumText(
                    nameof(EInventoryCategory), (int)row.InventoryCategory);
                entries.Add(new FS1.Views.Reward.RewardEntry(
                    row.Image, row.Name, row.ItemGrade, item.Amount.Value,
                    typeText, ResolveItemDescription(row)));
            }
            return entries;
        }

        // Prefer the dedicated tooltip description, falling back to the plain item
        // description, then empty (mirrors StoragePopupViewModel.ResolveItemDescription).
        private static string ResolveItemDescription(CmsItemRow row)
        {
            if (!string.IsNullOrEmpty(row.TooltipDescriptionTextSource))
            {
                return row.TooltipDescriptionText;
            }
            if (!string.IsNullOrEmpty(row.DescriptionTextSource))
            {
                return row.DescriptionText;
            }
            return string.Empty;
        }

        public void OnConstructClicked()
        {
            bottomTrayService.OpenBuild();
        }

        // BottomTraySection reports every Build-mode category-tab commit here (None = the
        // storage sentinel). Pure pass-through to the service — keeps the View→VM→Service
        // chain intact so the section never touches the App State directly. The MQ1 guided
        // tutorial awaits the resulting BottomTrayState.SelectedBuildCategory value.
        public void NotifyBuildCategorySelected(EConstructCategory category)
        {
            bottomTrayService.SetSelectedBuildCategory(category);
        }

        public void OnBottomTrayBackClicked()
        {
            bottomTrayService.Close();
        }

        public void OpenBottomTrayForBuild() => bottomTrayService.OpenBuild();

        public void OpenBottomTrayForPortList() => bottomTrayService.OpenPortList();

        public void OnChatSendClicked()
        {
        }

        public override void Dispose()
        {
            facilityStore.FacilityUpdated -= OnFacilityUpdated;
            trackStore.MainQuestChanged -= OnMainQuestChanged;
            trackStore.Loaded -= OnMainQuestChanged;
            itemStore.ItemsChanged -= OnInventoryChanged;
            rewardCts?.Cancel();
            rewardCts?.Dispose();
            rewardCts = null;
            lifetimeCts.Cancel();
            lifetimeCts.Dispose();
            IsMenuOpen.Dispose();
            IsExpandRowOpen.Dispose();
            PlayerName.Dispose();
            XpProgress.Dispose();
            QuestDesc.Dispose();
            QuestSub.Dispose();
            QuestProgress.Dispose();
            QuestProgressRatio.Dispose();
            QuestRewards.Dispose();
            QuestPhase.Dispose();
            storageVersion.Dispose();
            base.Dispose();
        }
    }

    // View-facing reward chip data. The VM owns the Texture2D reference but never
    // destroys it — IItemIconService's Addressables handle cache owns the lifetime
    // and shares the same texture with other Views (TopBar / Mail).
    public sealed class QuestRewardVm
    {
        public UnityEngine.Texture2D Icon { get; }
        public int Amount { get; }
        public FS1.Cms.EItemGrade Grade { get; }

        public QuestRewardVm(UnityEngine.Texture2D icon, int amount, FS1.Cms.EItemGrade grade)
        {
            Icon = icon;
            Amount = amount;
            Grade = grade;
        }
    }

    // Quest section display phase. Claiming is set transiently by the claim flow;
    // OnMainQuestChanged only ever produces InProgress / Completable / Terminal.
    public enum EQuestPhase
    {
        InProgress,
        Completable,
        Claiming,
        Terminal,
    }
}
