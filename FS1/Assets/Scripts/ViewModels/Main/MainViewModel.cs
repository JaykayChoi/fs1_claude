using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Base;
using FS1.Core.Navigation;
using FS1.Core.Ocean;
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
        // Login nickname source for the HUD profile name. Set once at login and stable for the
        // session (server + localbackend both supply it), so PlayerName is primed from it in the
        // ctor; the Exp profile recomputes reactively on itemStore.ItemsChanged.
        private readonly IAccountStore accountStore;
        private readonly IMailHudService mailHudService;
        // Server-mail cache (online + localbackend both populate it via NetworkEventBus). Read only
        // for the mail-button RedDot below — the unread state is pure display, so it lives here
        // as a ReactiveProperty rather than in a dedicated checker (CLIENT_RULE: display-only
        // flags stay in the ViewModel).
        private readonly IMailStore mailStore;
        // Friend-request cache for the friend-button red-dot (online + localbackend both populate it via
        // NetworkEventBus). Read only for IsFriendRedDotVisible below — the incoming-request state is pure
        // display, so it lives here as a ReactiveProperty, mirroring mailStore/IsMailRedDotVisible exactly.
        private readonly IFriendStore friendStore;
        private readonly IHomesteadOceanButtonRedDotChecker redDotChecker;
        private readonly IHarvestAllRedDotChecker harvestRedDotChecker;
        // Read-only fleet access for HUD judgments (e.g. whether the first fleet is already
        // moored at the homestead, which gates the Ocean 귀항 button).
        private readonly IFleetStore fleetStore;
        private readonly IReadOnlyQuestHudSectionState questHudSectionState;
        private readonly IReadOnlyGameplayInputBlockState inputBlockState;

        // Common unlock system (read state + evaluate-or-toast primitive). MainViewModel exposes
        // thin pass-throughs so the HUD sections reach unlock state and the locked-tap toast via
        // the shared MainViewModel they already hold, without each injecting the service.
        private readonly IUnlockService unlockService;

        // Quest section dependencies. ICmsProvider/ITrackStore/ITrackBackend/IItemIconService
        // are new ctor args; VContainer reflection-constructs MainViewModel so they auto-resolve
        // (all registered in ProjectLifetimeScope) with no MainView/composition-root edit.
        private readonly ICmsProvider cmsProvider;
        private readonly ITrackStore trackStore;
        private readonly ITrackBackend trackBackend;
        private readonly IItemIconService iconService;
        // Opens the reward-acquired (보상 획득) popup from a server-granted ItemDiff. Shared by
        // the quest-reward claim and harvest-all so the diff→entry mapping + open lives in ONE
        // place (CLIENT_RULE: per-callsite open stays out of transport). Auto-resolves via
        // VContainer (registered in ProjectLifetimeScope).
        private readonly IRewardPresentationService rewardPresentationService;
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

        // Claim sequencing. While true, OnQuestProgressChanged recomputes-but-does-not-push
        // (the reward publish fires synchronously inside the claim await, advancing the
        // quest before the claim animation finishes). Cleared 0.5s after the View reports
        // the animation done, or on AbortClaimSequence (View teardown self-heal).
        private bool suppressRenderUntilClaimAnimDone;

        public ReactiveProperty<bool> IsMenuOpen { get; } = new ReactiveProperty<bool>(false);
        public ReactiveProperty<string> PlayerName { get; } = new ReactiveProperty<string>("Captain");
        public ReactiveProperty<float> XpProgress { get; } = new ReactiveProperty<float>(0f);
        // Level badge text (e.g. "Lv 12") and the in-level Exp ratio text (e.g. "3,200 / 5,000",
        // "MAX" at the top level). Both recomputed by RefreshXp on every Exp-item change; defaults
        // match the hud-chrome.uxml design-time labels so the HUD never flashes a placeholder.
        public ReactiveProperty<string> Level { get; } = new ReactiveProperty<string>("Lv 1");
        public ReactiveProperty<string> XpText { get; } = new ReactiveProperty<string>("0 / 100");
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
        // HomesteadOceanButtonRedDotChecker; NavButtonsSection just toggles a class on this.
        public IReadOnlyReactiveProperty<bool> IsOceanRedDotVisible => redDotChecker.IsRedDotVisible;

        // RedDot badge on the homestead "모두 획득" (harvest-all) button: at least one placed
        // facility has collectable output. Pure delegation — the derivation lives in
        // HarvestAllRedDotChecker; HomesteadBottomButtonsSection just toggles a class on this.
        public IReadOnlyReactiveProperty<bool> IsHarvestRedDotVisible => harvestRedDotChecker.IsRedDotVisible;

        // RedDot badge on the top-right mail button: true while at least one mail is unread
        // (client state EMailState.Unread). Recomputed from IMailStore.HasUnread on every
        // MailsChanged (status load / read / receive / receiveAll / delete / session-expire),
        // so it falls back to false the instant the last unread mail is read. HudHeaderSection
        // just toggles the `hidden` class on this.
        private readonly ReactiveProperty<bool> isMailRedDotVisible = new ReactiveProperty<bool>();
        public IReadOnlyReactiveProperty<bool> IsMailRedDotVisible => isMailRedDotVisible;

        // RedDot badge on the friend button: true while the caller has at least one RECEIVED friend
        // request (IFriendStore.IncomingRequestCount > 0). Recomputed from the store on every
        // IncomingRequestsChanged (login friend/list load, live NewFriendRequest push, session-expire),
        // so it falls back to false the instant the last incoming request is cleared. HudHeaderSection
        // just toggles the `hidden` class on this (bound by another agent — do not touch it here).
        private readonly ReactiveProperty<bool> isFriendRedDotVisible = new ReactiveProperty<bool>();
        public IReadOnlyReactiveProperty<bool> IsFriendRedDotVisible => isFriendRedDotVisible;

        // True when the first fleet is currently moored at the homestead (정착지) port. Uses the
        // shared FleetDockStatus.IsDockedAtPort predicate — the SAME judgment the homestead
        // ship-arrival binder uses to decide the dock ship is docked — so the Ocean 귀항 button
        // can no-op (no confirm popup, no move) when the fleet is already home. Reads as "not
        // home" before fleet/CMS data is present (the correct default).
        public bool IsFirstFleetDockedAtHome()
        {
            CmsPortRow homePort = cmsProvider.GetPort(PortNoHomestead.Value);
            if (homePort == null)
            {
                return false;
            }
            return FleetDockStatus.IsDockedAtPort(
                fleetStore.FirstFleet, homePort.PosX, homePort.PosY);
        }

        // True when the 1함대 (FirstFleetIdx) has at least one ship composed into it. The Homestead
        // ocean button (sail out) is blocked with a toast when this is false — an empty fleet cannot
        // set sail.
        public bool HasFirstFleetShip()
        {
            foreach (Ship ship in fleetStore.Ships)
            {
                if (ship.FleetIdx == FleetStore.FirstFleetIdx)
                {
                    return true;
                }
            }
            return false;
        }

        // The non-homestead port the fleet can currently enter (null when none / red dot hidden).
        // Read by HomesteadBottomButtonsSection at ocean-button click to route to PortScene vs OceanScene and
        // pass the target port. Delegates to the tracker, which writes it atomically with the badge.
        public CmsPortRow EnterablePort => redDotChecker.EnterablePort;

        private readonly ReactiveProperty<int> storageVersion = new ReactiveProperty<int>(0);
        public IReadOnlyReactiveProperty<int> StorageVersion => storageVersion;

        public ReactiveProperty<bool> IsExpandRowOpen { get; } = new ReactiveProperty<bool>(false);

        // Unlock-system facade — thin pass-through to IUnlockService. IsUnlockVisible folds the
        // unlock + visible-when-locked flags for the HUD's hidden toggle; TryActivate runs the
        // real action when unlocked or shows the localized locked toast otherwise. UnlockChanged
        // is a pure pass-through (no subscription stored on the VM, nothing to dispose).
        public bool IsUnlockVisible(UnlockNo no) => unlockService.Evaluate(no).IsVisible;

        public bool IsUnlocked(UnlockNo no) => unlockService.Evaluate(no).IsUnlocked;

        public bool TryActivate(UnlockNo no, System.Action onUnlocked) =>
            unlockService.TryActivate(no, onUnlocked);

        public event System.Action UnlockChanged
        {
            add => unlockService.UnlockChanged += value;
            remove => unlockService.UnlockChanged -= value;
        }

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
            IAccountStore accountStore,
            IMailHudService mailHudService,
            IMailStore mailStore,
            IFriendStore friendStore,
            IHomesteadOceanButtonRedDotChecker redDotChecker,
            IHarvestAllRedDotChecker harvestRedDotChecker,
            IFleetStore fleetStore,
            ICmsProvider cmsProvider,
            ITrackStore trackStore,
            ITrackBackend trackBackend,
            IItemIconService iconService,
            PopupFactory<StoragePopupView> storagePopupFactory,
            IRewardPresentationService rewardPresentationService,
            IRewardPresentationState rewardPresentationState,
            IReadOnlyQuestHudSectionState questHudSectionState,
            IReadOnlyGameplayInputBlockState inputBlockState,
            IUnlockService unlockService)
        {
            this.eventBus = eventBus;
            this.facilityBackend = facilityBackend;
            this.bottomTrayService = bottomTrayService;
            this.bottomTrayState = bottomTrayState;
            this.facilityStore = facilityStore;
            this.itemStore = itemStore;
            this.accountStore = accountStore;
            this.mailHudService = mailHudService;
            this.mailStore = mailStore;
            this.friendStore = friendStore;
            this.redDotChecker = redDotChecker;
            this.harvestRedDotChecker = harvestRedDotChecker;
            this.fleetStore = fleetStore;
            this.questHudSectionState = questHudSectionState;
            this.inputBlockState = inputBlockState;
            this.unlockService = unlockService;
            this.cmsProvider = cmsProvider;
            this.trackStore = trackStore;
            this.trackBackend = trackBackend;
            this.iconService = iconService;
            this.storagePopupFactory = storagePopupFactory;
            this.rewardPresentationService = rewardPresentationService;
            this.rewardPresentationState = rewardPresentationState;
            facilityStore.FacilityUpdated += OnFacilityUpdated;

            // HUD profile Exp: recompute level/progress/text whenever the Exp item changes (quest
            // reward or facility harvest both arrive as an ItemDiff that bumps ItemsChanged). Exp
            // is an inventory item, so there is no dedicated event. Prime once now — the HUD spawns
            // lazily after login, so the Exp item may already be cached.
            itemStore.ItemsChanged += RefreshXp;
            RefreshXp();

            // Profile name: the login nickname is set once and stable for the session, so prime it
            // here (no Login-event subscription needed). Keep the "Captain" default when the
            // nickname is not yet available (pre-login race).
            string nickname = accountStore.Nickname;
            if (!string.IsNullOrEmpty(nickname))
            {
                PlayerName.Value = nickname;
            }

            // Mail-button RedDot: derive once now (the status snapshot may already be loaded
            // when this VM is built lazily with the HUD) and keep it in sync on every mutation.
            mailStore.MailsChanged += OnMailsChanged;
            OnMailsChanged();

            // Friend-button RedDot: derive once now (the login friend/list may already be cached when
            // this VM is built lazily with the HUD) and keep it in sync on every incoming-count change.
            friendStore.IncomingRequestsChanged += OnIncomingRequestsChanged;
            OnIncomingRequestsChanged();

            // Quest UI is a read-only consumer of TrackStore's unified progress. TrackStore is
            // the tracking aggregator: it recomputes ActiveQuestProgress wholesale on EVERY
            // dispatch (server status/accept/reward/trackdiff OR client item/facility change) and
            // raises the BROAD ProgressChanged. Every identity path (status/accept/reward) also
            // chains ProgressChanged, so subscribing to ProgressChanged alone covers identity
            // advance AND current-state ticks — no separate MainQuestChanged / Loaded progress
            // subscription, and no item/facility quest subscription, are needed here anymore.
            trackStore.ProgressChanged += OnQuestProgressChanged;

            if (trackStore.MainQuest != null)
            {
                OnQuestProgressChanged();
            }
        }

        // Recompute the mail-button RedDot from the live mail cache. HasUnread is UnreadCount > 0
        // (any mail with client state EMailState.Unread); the ReactiveProperty setter only raises
        // ValueChanged on a real transition, so repeated MailsChanged with the same unread state
        // is a no-op for the View.
        private void OnMailsChanged()
        {
            isMailRedDotVisible.Value = mailStore.HasUnread;
        }

        // Recompute the friend-button RedDot from the live incoming-request count. IncomingRequestCount
        // > 0 => at least one received request to review; the ReactiveProperty setter only raises on a
        // real transition, so a repeated IncomingRequestsChanged with the same count is a View no-op.
        private void OnIncomingRequestsChanged()
        {
            isFriendRedDotVisible.Value = friendStore.IncomingRequestCount > 0;
        }

        private void OnFacilityUpdated()
        {
            // Non-quest concern: the storage popup re-reads facilities on this bump. The quest
            // progress recompute that USED to live here moved into TrackStore (the aggregator
            // now owns current-state derivation + the ProgressChanged broadcast) — MainViewModel
            // no longer recomputes quest progress on a facility tick.
            storageVersion.Value++;
        }

        // Recompute the HUD profile Exp state from the live Exp-item amount. Reads the CURRENT
        // amount each call (stateless — a future Exp-spend renders a level-down correctly) and
        // derives level + in-level progress via the CmsEx helper.
        //   - ExpItemNo == 0 (no Exp item defined / degenerate CMS): level 0, empty bar, no throw.
        //   - Max level: full bar, "MAX" ratio text (the helper's 0 next-requirement sentinel).
        private void RefreshXp()
        {
            int expItemNo = CmsEx.ExpItemNo;
            if (expItemNo == 0)
            {
                Level.Value = "Lv 0";
                XpProgress.Value = 0f;
                XpText.Value = "0 / 0";
                return;
            }

            long totalExp = itemStore.GetItemAmount(new ItemNo(expItemNo));
            CmsEx.UserLevelProgress progress = CmsEx.UserLevelProgressFromExp(totalExp);
            Level.Value = $"Lv {progress.Level}";
            XpProgress.Value = progress.InLevelProgress01;
            // RequiredExpForNextLevel == 0 is the helper's no-next-requirement sentinel — set at the
            // top level (IsMaxLevel) AND on the degenerate non-positive-span guard (IsMaxLevel false).
            // Render "MAX" for BOTH so the degenerate path never shows "X / 0" (matches the sentinel
            // contract documented on UserLevelProgress.RequiredExpForNextLevel).
            XpText.Value = progress.IsMaxLevel || progress.RequiredExpForNextLevel == 0
                ? "MAX"
                : $"{progress.CurrentExpIntoLevel:N0} / {progress.RequiredExpForNextLevel:N0}";
        }

        // Recompute the quest section from the TrackStore's cached ActiveQuestProgress + the
        // current MainQuest's CMS row and push the presentation ReactiveProperties. Idempotent:
        // always reads the live trackStore.MainQuest / ActiveQuestProgress and never accumulates,
        // so a duplicate/double-fire ProgressChanged (e.g. dual ItemDiff+TrackDiff, or a localbackend
        // reward publishing a full TrackStatus) is harmless.
        private void OnQuestProgressChanged()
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
            // Unified progress is owned + cached by the aggregator. Read the snapshot it
            // recomputed before raising ProgressChanged — no per-type derivation here anymore.
            int current = trackStore.ActiveQuestProgress;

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
            // SYNCHRONOUSLY inside RewardMainQuestAsync (localbackend publishes a full
            // TrackStatus → Loaded + MainQuestChanged), so the advance event fires during
            // the await. If the flag were set after, the next quest would snap in before
            // the claim animation, breaking the 0.5s sequencing.
            suppressRenderUntilClaimAnimDone = true;
            QuestPhase.Value = EQuestPhase.Claiming;

            // Decide the presentation LATCH from CMS BEFORE the await — latch only, NOT the
            // popup content. The reward response advances the quest SYNCHRONOUSLY inside
            // RewardMainQuestAsync (firing MainQuestFlowService's next-quest gate during the
            // await), so the gate must already be held when that happens. The CMS row tells us
            // whether this quest grants ANYTHING (so we know to defer the next dialogue); the
            // actual items shown come from the server grant post-await. Reading CMS pre-await
            // also avoids resolving the NEXT quest's row (the quest has already advanced by the
            // time the await returns).
            bool hasReward = ClaimedQuestHasCmsReward();

            // Defer the next quest's start dialogue until the reward popup is dismissed — but
            // ONLY when the claimed quest grants rewards (no grant ⇒ no popup opens, so
            // deferring would strand the gate). Set BEFORE the await. Cleared by RewardPopupView
            // on close, or in the failure / empty-grant paths below.
            if (hasReward)
            {
                rewardPresentationState.SetPresenting(true);
            }

            bool claimed = false;
            bool popupOpened = false;
            try
            {
                NetworkResponse<FS1.Network.L2C.TrackMainQuestReward> resp =
                    await trackBackend.RewardMainQuestAsync();
                claimed = resp.IsSuccess;
                if (claimed)
                {
                    // Render the SERVER-GRANTED ItemDiff (the authoritative award), never the
                    // CMS reward rows — the server decides what was actually granted. The
                    // shared service maps the diff→entries and opens the popup; an empty /
                    // null grant opens nothing (returns false).
                    popupOpened = rewardPresentationService.ShowFromDiff(resp.Data?.ItemDiff);
                }
                return claimed;
            }
            finally
            {
                // Any non-success exit — rejected, cancelled, OR any thrown exception — MUST
                // clear suppression and restore the visible state. Otherwise OnQuestProgressChanged
                // early-returns forever and the quest section freezes for the session: the HUD
                // is DontDestroyOnLoad, so Teardown/AbortClaimSequence only runs at session end
                // and cannot heal a mid-session stuck flag. On a thrown exception the flag is
                // cleared here before it propagates out of the fire-and-forget caller.
                if (!claimed)
                {
                    suppressRenderUntilClaimAnimDone = false;
                    OnQuestProgressChanged();
                }

                // Release the deferral latch whenever the popup did NOT open: a failed claim,
                // OR a successful claim whose server grant was empty (CMS said "has reward" so
                // we latched pre-await, but the authoritative grant turned out empty — e.g. a
                // reward-less terminal quest). The popup owns the latch ONLY when it actually
                // opened; otherwise the next quest's deferred start dialogue would be stranded.
                if (hasReward && !popupOpened)
                {
                    rewardPresentationState.SetPresenting(false);
                }
            }
        }

        // Latch-only pre-await check: does the CURRENT (about-to-be-claimed) main quest grant
        // ANY reward per CMS? Used solely to decide whether to set the presentation latch
        // BEFORE the claim await (the quest advances synchronously inside the await). The
        // popup's actual CONTENT comes from the server-granted ItemDiff post-await — this only
        // tells us whether to defer the next quest's start dialogue. Read pre-await so it
        // resolves the claimed quest's row, not the next quest's (already advanced afterward).
        private bool ClaimedQuestHasCmsReward()
        {
            FS1.Network.MainQuest mq = trackStore.MainQuest;
            if (mq == null)
            {
                return false;
            }
            CmsMainQuestRow row = cmsProvider.GetMainQuest(mq.No);
            if (row?.RewardItemNosRows == null)
            {
                return false;
            }
            for (int i = 0; i < row.RewardItemNosRows.Count; i++)
            {
                if (row.RewardItemNosRows[i] != null)
                {
                    return true;
                }
            }
            return false;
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
            OnQuestProgressChanged();
        }

        // Self-heal (View teardown mid-claim — HUD hidden / scene swap before the
        // animation-finished callback). Clear suppression so the section can never freeze
        // for the session; the next status load / HUD show recomputes from current state.
        public void AbortClaimSequence()
        {
            suppressRenderUntilClaimAnimDone = false;
        }

        public IReadOnlyList<Facility> Facilities => facilityStore.Facilities;

        // Warehouse-only material check — kept for the IsProducing animation predicate and any
        // legacy caller. The BUILD purchase gate uses IsAnyBuildMaterialShort instead (cargo-aware).
        public bool HasEnoughMaterials(CmsFacilityRow facility) => itemStore.HasEnoughMaterials(facility);

        // True when at least one of the facility's build materials cannot be covered by the COMBINED
        // homestead pool (warehouse stock + the first fleet's docked 선창 hold) — the same fallback
        // the go server/localbackend authority itself draws from. Drives BOTH the bottom-tray build card's
        // red cost cue AND the build purchase pre-check (so a cargo-covered build is not wrongly
        // blocked, and the red cue matches what is actually buildable). The authority stays
        // authoritative — this is a UX pre-flight, not a security gate.
        public bool IsAnyBuildMaterialShort(CmsFacilityRow facility)
        {
            if (facility?.MaterialItemNosRows == null || facility.MaterialItemNosRows.Count == 0)
            {
                return false;
            }
            for (int i = 0; i < facility.MaterialItemNosRows.Count; i++)
            {
                CmsItemRow materialRow = facility.MaterialItemNosRows[i];
                if (materialRow == null)
                {
                    continue;
                }
                // Parallel arrays; a missing amount defaults to 1 (the build-cost convention used
                // by the catalog card's MakeCatalogItem fallback).
                int required = i < facility.MaterialItemAmounts.Count ? facility.MaterialItemAmounts[i] : 1;
                long owned = HomesteadCargoAvailability.CombinedOwned(
                    itemStore, fleetStore, cmsProvider, new ItemNo(materialRow.No));
                if (owned < required)
                {
                    return true;
                }
            }
            return false;
        }

        // True when the player already owns the CMS-max number of this facility (placed +
        // inventory) — the client mirror of the go server/localbackend buy count-limit (CanIncItemAmount).
        // Checked BEFORE the material pre-check so a maxed facility shows the dedicated max-count
        // toast instead of a resource-shortfall message. MaxAmount <= 0 means "no limit". The
        // authority stays authoritative (it re-checks and is the source of truth on the wire).
        public bool IsFacilityAtMaxCount(CmsFacilityRow facility)
        {
            if (facility?.ItemNoRow == null)
            {
                return false;
            }
            long max = facility.ItemNoRow.MaxAmount;
            if (max <= 0)
            {
                return false;
            }
            return facilityStore.CountByNo(facility.No) >= max;
        }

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
        // fit are authority (go server / localbackend) decisions, so the client never pre-judges:
        // - On success it shows the server-granted response ItemDiff in the reward popup via
        //   the shared IRewardPresentationService (diff→entry mapping + open). An empty mapped
        //   grant opens nothing.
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

            rewardPresentationService.ShowFromDiff(resp.Data.ItemDiff);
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

        // Hide the tray WITHOUT clearing its category — the facility-edit hide path (View→VM→Service,
        // so the section never calls the service directly). Distinct from OnBottomTrayBackClicked,
        // which uses Close() (category→None for the guided tutorial). See BottomTraySection.BeginEditHide.
        public void HideBottomTrayPreservingState()
        {
            bottomTrayService.HidePreservingState();
        }

        public void OpenBottomTrayForBuild() => bottomTrayService.OpenBuild();

        public void OpenBottomTrayForPortList() => bottomTrayService.OpenPortList();

        // The single encoding of "a persistent-chrome tap dismisses the bottom tray." Called from
        // HudChromeView's PointerDown interceptor on the profile / quest / top-right roots, so any
        // tap on those chrome regions (button OR dead-space, unlocked OR locked-and-toasting) closes
        // an open tray FIRST, then the tap's own action (quest claim/guide, mail/storage/auction/…)
        // runs on PointerUp. World/facility taps go through FacilityClickHandler and never reach here,
        // so they are unaffected. Close() (not HidePreservingState) — the closed tray's defined state
        // clears SelectedBuildCategory; a stale category behind a gone tray would be the inconsistency.
        public void CloseBottomTrayIfOpen()
        {
            if (IsBottomTrayOpen.Value)
            {
                bottomTrayService.Close();
            }
        }

        public void OnChatSendClicked()
        {
        }

        public override void Dispose()
        {
            facilityStore.FacilityUpdated -= OnFacilityUpdated;
            itemStore.ItemsChanged -= RefreshXp;
            mailStore.MailsChanged -= OnMailsChanged;
            friendStore.IncomingRequestsChanged -= OnIncomingRequestsChanged;
            trackStore.ProgressChanged -= OnQuestProgressChanged;
            rewardCts?.Cancel();
            rewardCts?.Dispose();
            rewardCts = null;
            lifetimeCts.Cancel();
            lifetimeCts.Dispose();
            IsMenuOpen.Dispose();
            IsExpandRowOpen.Dispose();
            PlayerName.Dispose();
            XpProgress.Dispose();
            Level.Dispose();
            XpText.Dispose();
            QuestDesc.Dispose();
            QuestSub.Dispose();
            QuestProgress.Dispose();
            QuestProgressRatio.Dispose();
            QuestRewards.Dispose();
            QuestPhase.Dispose();
            storageVersion.Dispose();
            isMailRedDotVisible.Dispose();
            isFriendRedDotVisible.Dispose();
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
    // OnQuestProgressChanged only ever produces InProgress / Completable / Terminal.
    public enum EQuestPhase
    {
        InProgress,
        Completable,
        Claiming,
        Terminal,
    }
}
