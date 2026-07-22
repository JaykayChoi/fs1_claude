using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core;
using FS1.Core.UI;
using FS1.Factories;
using FS1.Models.Application;
using FS1.ViewModels.Main;
using FS1.Views.Common;

namespace FS1.Views.Main.Sections
{
    public sealed class HudHeaderSection : MainViewSection
    {
        private const string LocTable = "CommonUI";
        private const string LocQuestComplete = "Loc_Quest_Complete";
        private const string LocQuestTapToClaim = "Loc_Quest_TapToClaim";
        // Glow pulse half-period (ms): the dot toggles the pulse class on this interval;
        // the dot's USS scale transition (0.7s) smooths each toggle into a breathing pulse.
        private const long GlowPulseMs = 700;

        private Label avatarInitial;
        private StrokeFillLabel profileName;
        private VisualElement xpFill;
        private StrokeFillLabel xpLv;
        private StrokeFillLabel xpText;

        private StrokeFillLabel questDesc;
        private StrokeFillLabel questSub;
        private StrokeFillLabel questTitle;
        private VisualElement questDot;
        private VisualElement questChest;
        private VisualElement questRoot;
        private VisualElement questProgressFill;
        private StrokeFillLabel questProgressRatio;
        private VisualElement questRewards;
        private StrokeFillLabel questTapHint;

        // Quest card content-swap timings (AnimateQuestSwapAsync). Out/in must stay slightly
        // ABOVE the matching USS transition durations (swap-out 0.2 s / swap-in 0.25 s in
        // main-view.uss) so a class is never removed mid-transition; the blank delay covers
        // the VM's 0.5 s reveal window (OnClaimAnimationFinished → delayed re-render).
        private const int SwapOutMs = 220;
        private const int SwapBlankMs = 560;
        private const int SwapInMs = 300;

        // Claim celebration — parameters ported 1:1 from the original design
        // (reference/claude_design/backup/quest.html, celebration: 'medium'): 14 SVG icon
        // particles burst radially from the quest marker (distance 80+rand·50 px with an
        // 18 px upward bias — positive constant, SUBTRACTED from the y delta — scale
        // 0.6..1.4, rotation ±360°, duration 900..1600 ms, ease-out), while each reward
        // floats up 46 px with its amount and fades (1.5 s, 90 ms stagger).
        private const int BurstParticleCount = 14;
        private const float BurstBaseDistancePx = 80f;
        private const float BurstRandDistancePx = 50f;
        private const float BurstUpwardBiasPx = 18f;
        private const int BurstBaseDurMs = 900;
        private const int BurstRandDurMs = 700;
        private const int FloaterDurMs = 1500;
        private const int FloaterStaggerMs = 90;
        private const float ParticleSizePx = 22f;

        // The burst's icon pool (coin/gem/star/orb/sparkle VectorImages), cycled across
        // particles — wired on the MainView prefab and passed through the ctor.
        private readonly IReadOnlyList<VectorImage> burstIcons;

        // Opens the 함대 편성(FleetPopup) when the top-right fleet button is tapped (and unlocked).
        private readonly FleetPopupFactory fleetPopupFactory;

        // Opens the 거래소 HUD when the auction button is tapped. Unlock-gated by UnlockNoAuction
        // through auctionBinder (BindEvents), like the other top-right buttons.
        private readonly IAuctionHudService auctionHudService;
        // 길드 HUD opener for the top-right guild button (direct-wired, no unlock gate).
        private readonly IGuildHudService guildHudService;

        // Opens the 친구 팝업(FriendPopupView) from the top-right friend button. Direct-wired with no
        // unlock gate, mirroring guildHudService; PopupFactory is parameterless so .Open() lazily
        // caches the view instance and shows the popup.
        private readonly PopupFactory<FS1.Views.Friend.FriendPopupView> friendPopupFactory;

        // Opens the MainQuestGuide highlight when the quest section is tapped and no reward is
        // claimable.
        private readonly IMainQuestGuideService mainQuestGuideService;

        // Idle auto-trigger: raises Triggered after GuideTriggerIdleSec of inactivity so the quest
        // section behaves as if tapped. Subscribed in BindEvents to the SAME OnQuestClicked the
        // real tap uses, reusing the claim/guide branch + the View-only claim animation.
        private readonly IQuestIdleTriggerNotifier questIdleTrigger;

        // Read-only friend-visit state. Used ONLY to suppress the idle quest-section hint while
        // visiting a friend's homestead (the visitor chrome set omits Quest, so the region is hidden
        // and a hint would have nothing to point at). It gates NO top-right button visibility.
        private readonly IReadOnlyFriendVisitState friendVisitState;

        // Recurring glow-pulse handle for the completable marker; null when not pulsing.
        private IVisualElementScheduledItem glowSchedule;
        private bool glowPulseOn;
        // Claim click manipulator on the quest root (down+up on the same element).
        private Clickable questClickable;
        // The cap label's design-time text ("MAIN QUEST"), restored when the quest leaves
        // the completable/terminal states.
        private string defaultQuestTitle;
        private EQuestPhase currentQuestPhase;

        private Button unfoldButton;
        private Button eventButton;
        private Button mailButton;
        private VisualElement mailRedDot;
        private Button storageButton;
        private Button extraMenuButton;
        private Button crewButton;
        private Button fleetButton;
        private Button auctionButton;
        private Button guildButton;
        private Button friendButton;
        private VisualElement friendRedDot;

        // Unlock binders for the top-right cluster. Each owns its button's click (routed through
        // the unlock toast gate) and is the single writer of the wrapping fbtn-col's hidden class
        // (so the button's label hides with it, and survivors stay flush-right with no gap).
        // Crew/Fleet have no real action yet — their onUnlocked is a no-op, so a locked-but-visible
        // tap still toasts. extra-menu is NOT an unlock target.
        private UnlockBinder unfoldBinder;
        private UnlockBinder eventBinder;
        private UnlockBinder mailBinder;
        private UnlockBinder storageBinder;
        private UnlockBinder crewBinder;
        private UnlockBinder fleetBinder;
        private UnlockBinder auctionBinder;

        private VisualElement expandRow;
        private StrokeFillLabel unfoldLabel;
        private StrokeFillLabel crewLabel;
        private StrokeFillLabel fleetLabel;
        private StrokeFillLabel auctionLabel;
        private StrokeFillLabel guildLabel;
        private StrokeFillLabel friendLabel;
        private StrokeFillLabel eventLabel;
        private StrokeFillLabel mailLabel;
        private StrokeFillLabel storageLabel;
        private StrokeFillLabel menuLabel;

        public HudHeaderSection(
            VisualElement root, MainViewModel viewModel, IReadOnlyList<VectorImage> burstIcons,
            FleetPopupFactory fleetPopupFactory, IAuctionHudService auctionHudService,
            IGuildHudService guildHudService,
            PopupFactory<FS1.Views.Friend.FriendPopupView> friendPopupFactory,
            IMainQuestGuideService mainQuestGuideService,
            IQuestIdleTriggerNotifier questIdleTrigger,
            IReadOnlyFriendVisitState friendVisitState)
            : base(root, viewModel)
        {
            this.burstIcons = burstIcons;
            this.fleetPopupFactory = fleetPopupFactory;
            this.auctionHudService = auctionHudService;
            this.guildHudService = guildHudService;
            this.friendPopupFactory = friendPopupFactory;
            this.mainQuestGuideService = mainQuestGuideService;
            this.questIdleTrigger = questIdleTrigger;
            this.friendVisitState = friendVisitState;
        }

        public override void Setup()
        {
            QueryElements();
            // Capture the design-time cap label before any phase swap so it can be restored.
            defaultQuestTitle = questTitle != null ? questTitle.text : "MAIN QUEST";
            BindEvents();
            RefreshInitial();
            RefreshLabels();
        }

        public override void Teardown()
        {
            StopQuestGlow();
            // Self-heal: if the HUD is torn down mid-claim (before the burst's
            // animation-finished callback), clear the VM's render suppression so the
            // quest section can never freeze for the session.
            viewModel.AbortClaimSequence();
            UnbindEvents();
        }

        public override void OnLocaleChanged()
        {
            RefreshLabels();
            // Re-resolve the quest cap label: while completable/terminal it shows the
            // localized "퀘스트 완료", which must follow a locale switch. Re-applying the
            // current phase is idempotent for the marker/fill/glow.
            OnQuestPhaseChanged(currentQuestPhase);
            OnExpandRowOpenChanged(viewModel.IsExpandRowOpen.Value);
        }

        private void QueryElements()
        {
            avatarInitial = root.Q<Label>("main-hud__avatar-initial");
            profileName = root.Q<StrokeFillLabel>("main-hud__profile-name");
            xpFill = root.Q<VisualElement>("main-hud__xp-fill");
            xpLv = root.Q<StrokeFillLabel>("main-hud__xp-lv");
            xpText = root.Q<StrokeFillLabel>("main-hud__profile-xp-text");

            questRoot = root.Q<VisualElement>("main-hud__quest");
            questTitle = root.Q<StrokeFillLabel>("main-hud__quest-title");
            questDot = root.Q<VisualElement>("main-hud__quest-dot");
            questChest = root.Q<VisualElement>("main-hud__quest-chest");
            questTapHint = root.Q<StrokeFillLabel>("main-hud__quest-tap-hint");
            questDesc = root.Q<StrokeFillLabel>("main-hud__quest-desc");
            questSub = root.Q<StrokeFillLabel>("main-hud__quest-sub");
            questProgressFill = root.Q<VisualElement>("main-hud__quest-progress-fill");
            questProgressRatio = root.Q<StrokeFillLabel>("main-hud__quest-progress-ratio");
            questRewards = root.Q<VisualElement>("main-hud__quest-rewards");

            unfoldButton = root.Q<Button>("main-hud__unfold-button");
            eventButton = root.Q<Button>("main-hud__event-button");
            mailButton = root.Q<Button>("main-hud__mail-button");
            mailRedDot = root.Q<VisualElement>("main-hud__mail-red-dot");
            storageButton = root.Q<Button>("main-hud__storage-button");
            extraMenuButton = root.Q<Button>("main-hud__extra-menu-button");
            crewButton = root.Q<Button>("main-hud__crew-button");
            fleetButton = root.Q<Button>("main-hud__fleet-button");
            auctionButton = root.Q<Button>("main-hud__auction-button");
            guildButton = root.Q<Button>("main-hud__guild-button");
            friendButton = root.Q<Button>("main-hud__friend-button");
            friendRedDot = root.Q<VisualElement>("main-hud__friend-red-dot");

            expandRow = root.Q<VisualElement>("main-hud__expand-row");
            unfoldLabel = root.Q<StrokeFillLabel>("main-hud__unfold-label");
            crewLabel = root.Q<StrokeFillLabel>("main-hud__crew-label");
            fleetLabel = root.Q<StrokeFillLabel>("main-hud__fleet-label");
            auctionLabel = root.Q<StrokeFillLabel>("main-hud__auction-label");
            guildLabel = root.Q<StrokeFillLabel>("main-hud__guild-label");
            friendLabel = root.Q<StrokeFillLabel>("main-hud__friend-label");
            eventLabel = root.Q<StrokeFillLabel>("main-hud__event-label");
            mailLabel = root.Q<StrokeFillLabel>("main-hud__mail-label");
            storageLabel = root.Q<StrokeFillLabel>("main-hud__storage-label");
            menuLabel = root.Q<StrokeFillLabel>("main-hud__menu-label");
        }

        private void BindEvents()
        {
            // Unlock-gated top-right buttons. The binder owns each click (the old direct
            // `.clicked +=` is removed so a locked tap can't double-fire) and the wrapping
            // fbtn-col's hidden class. Fleet opens the 함대 편성 popup (no focus ship — the HUD
            // button carries no specific ship context); Crew has no real action yet (no-op
            // onUnlocked) so a locked-but-visible tap still toasts. extra-menu is NOT an unlock
            // target — keep it direct.
            unfoldBinder = UnlockBinder.Bind(
                unfoldButton, unfoldButton?.parent, UnlockNoTopRightExpandButton.Value, viewModel,
                viewModel.OnUnfoldClicked);
            eventBinder = UnlockBinder.Bind(
                eventButton, eventButton?.parent, UnlockNoEventButton.Value, viewModel,
                viewModel.OnEventClicked);
            mailBinder = UnlockBinder.Bind(
                mailButton, mailButton?.parent, UnlockNoMailButton.Value, viewModel,
                viewModel.OnMailClicked);
            storageBinder = UnlockBinder.Bind(
                storageButton, storageButton?.parent, UnlockNoStorageButton.Value, viewModel,
                viewModel.OnStorageClicked);
            crewBinder = UnlockBinder.Bind(
                crewButton, crewButton?.parent, UnlockNoCrewButton.Value, viewModel, NoOp);
            fleetBinder = UnlockBinder.Bind(
                fleetButton, fleetButton?.parent, UnlockNoFleetButton.Value, viewModel,
                OpenFleetPopup);
            if (extraMenuButton != null) extraMenuButton.clicked += viewModel.ToggleMenu;
            // 거래소 — unlock-gated by UnlockNoAuction (the binder owns the click + the wrapping
            // fbtn-col's hidden class); a locked-but-visible tap toasts instead of opening.
            auctionBinder = UnlockBinder.Bind(
                auctionButton, auctionButton?.parent, UnlockNoAuction.Value, viewModel,
                OpenAuctionHud);
            // 길드 — direct-wired (no unlock gate; always available once the top-right cluster shows).
            if (guildButton != null) guildButton.clicked += OpenGuildHud;
            // 친구 — direct-wired like 길드 (no unlock gate); opens the 친구 팝업(FriendPopupView).
            if (friendButton != null) friendButton.clicked += OpenFriendPopup;

            viewModel.PlayerName.ValueChanged += OnPlayerNameChanged;
            viewModel.XpProgress.ValueChanged += OnXpProgressChanged;
            viewModel.Level.ValueChanged += OnLevelChanged;
            viewModel.XpText.ValueChanged += OnXpTextChanged;
            viewModel.QuestDesc.ValueChanged += OnQuestDescChanged;
            viewModel.QuestSub.ValueChanged += OnQuestSubChanged;
            viewModel.QuestProgress.ValueChanged += OnQuestProgressChanged;
            viewModel.QuestProgressRatio.ValueChanged += OnQuestProgressRatioChanged;
            viewModel.QuestRewards.ValueChanged += OnQuestRewardsChanged;
            viewModel.QuestPhase.ValueChanged += OnQuestPhaseChanged;
            viewModel.IsExpandRowOpen.ValueChanged += OnExpandRowOpenChanged;
            viewModel.IsQuestSectionHidden.ValueChanged += OnQuestSectionHiddenChanged;

            // Mail-button RedDot (any unread mail). Pure class toggle; the unread derivation
            // lives behind MainViewModel.IsMailRedDotVisible. Sync once now because the VM may
            // have evaluated before this section was set up (lazy HUD spawn vs eager mail load).
            viewModel.IsMailRedDotVisible.ValueChanged += OnMailRedDotChanged;
            OnMailRedDotChanged(viewModel.IsMailRedDotVisible.Value);

            // Friend-button RedDot (received friend requests). Mirrors the mail red-dot exactly:
            // a pure class toggle behind MainViewModel.IsFriendRedDotVisible, synced once now
            // because the VM may have evaluated before this section was set up.
            viewModel.IsFriendRedDotVisible.ValueChanged += OnFriendRedDotChanged;
            OnFriendRedDotChanged(viewModel.IsFriendRedDotVisible.Value);

            // Claim on click. Clickable (down+up on the same element) gives true click
            // semantics so a press-then-drag does not fire an accidental reward claim.
            if (questRoot != null)
            {
                questClickable = new Clickable(OnQuestClicked);
                questRoot.AddManipulator(questClickable);
            }

            // Idle auto-trigger: the first highlight is ALWAYS the quest section itself (not a
            // guide target). Tapping the highlighted quest section then runs OnQuestClicked, which
            // proceeds into the real guide / reward claim.
            if (questIdleTrigger != null)
            {
                questIdleTrigger.Triggered += OnIdleTriggered;
            }
        }

        private void UnbindEvents()
        {
            unfoldBinder?.Dispose();
            eventBinder?.Dispose();
            mailBinder?.Dispose();
            storageBinder?.Dispose();
            crewBinder?.Dispose();
            fleetBinder?.Dispose();
            auctionBinder?.Dispose();
            unfoldBinder = null;
            eventBinder = null;
            mailBinder = null;
            storageBinder = null;
            crewBinder = null;
            fleetBinder = null;
            auctionBinder = null;
            if (extraMenuButton != null) extraMenuButton.clicked -= viewModel.ToggleMenu;
            // 친구 button click was direct-wired in BindEvents (no binder to Dispose), so unsubscribe
            // it here symmetrically — same cleanup extra-menu does for its direct wiring.
            if (friendButton != null) friendButton.clicked -= OpenFriendPopup;

            viewModel.PlayerName.ValueChanged -= OnPlayerNameChanged;
            viewModel.XpProgress.ValueChanged -= OnXpProgressChanged;
            viewModel.Level.ValueChanged -= OnLevelChanged;
            viewModel.XpText.ValueChanged -= OnXpTextChanged;
            viewModel.QuestDesc.ValueChanged -= OnQuestDescChanged;
            viewModel.QuestSub.ValueChanged -= OnQuestSubChanged;
            viewModel.QuestProgress.ValueChanged -= OnQuestProgressChanged;
            viewModel.QuestProgressRatio.ValueChanged -= OnQuestProgressRatioChanged;
            viewModel.QuestRewards.ValueChanged -= OnQuestRewardsChanged;
            viewModel.QuestPhase.ValueChanged -= OnQuestPhaseChanged;
            viewModel.IsExpandRowOpen.ValueChanged -= OnExpandRowOpenChanged;
            viewModel.IsQuestSectionHidden.ValueChanged -= OnQuestSectionHiddenChanged;
            viewModel.IsMailRedDotVisible.ValueChanged -= OnMailRedDotChanged;
            viewModel.IsFriendRedDotVisible.ValueChanged -= OnFriendRedDotChanged;

            if (questRoot != null && questClickable != null)
            {
                questRoot.RemoveManipulator(questClickable);
                questClickable = null;
            }

            if (questIdleTrigger != null)
            {
                questIdleTrigger.Triggered -= OnIdleTriggered;
            }
        }

        private void RefreshInitial()
        {
            OnPlayerNameChanged(viewModel.PlayerName.Value);
            OnXpProgressChanged(viewModel.XpProgress.Value);
            OnLevelChanged(viewModel.Level.Value);
            OnXpTextChanged(viewModel.XpText.Value);
            OnQuestDescChanged(viewModel.QuestDesc.Value);
            OnQuestSubChanged(viewModel.QuestSub.Value);
            OnQuestProgressChanged(viewModel.QuestProgress.Value);
            OnQuestProgressRatioChanged(viewModel.QuestProgressRatio.Value);
            OnQuestRewardsChanged(viewModel.QuestRewards.Value);
            OnQuestPhaseChanged(viewModel.QuestPhase.Value);
            OnExpandRowOpenChanged(viewModel.IsExpandRowOpen.Value);
            // Apply the hidden state in Setup (runs synchronously in MainView.Start, before the
            // first frame renders) so the quest section is ALREADY hidden when the HUD first
            // appears during the MQ1 cinematic — it must never flash visible then disappear.
            OnQuestSectionHiddenChanged(viewModel.IsQuestSectionHidden.Value);
        }

        private void RefreshLabels()
        {
            SetLabel(crewLabel, "Loc_Top_Crew");
            SetLabel(fleetLabel, "Loc_Top_Fleet");
            SetLabel(auctionLabel, "Loc_Top_Auction");
            SetLabel(guildLabel, "Loc_Top_Guild");
            // Loc_Top_Friend is not yet authored in the CommonUI table, so resolve it through the
            // missing-key guard (ResolveLoc) with a Korean fallback ("친구") — same guard the quest
            // cap/tap-hint labels use. Bare SetLabel would render the "No translation" placeholder
            // until the entry exists; when authored, ResolveLoc returns the localized text instead.
            if (friendLabel != null)
            {
                friendLabel.text = ResolveLoc("Loc_Top_Friend", "친구");
            }
            SetLabel(eventLabel, "Loc_Top_Event");
            SetLabel(mailLabel, "Loc_Top_Mail");
            SetLabel(storageLabel, "Loc_Top_Storage");
            SetLabel(menuLabel, "Loc_Top_Menu");
        }

        private static void SetLabel(StrokeFillLabel label, string key)
        {
            if (label == null) return;
            label.text = LocalizationSettings.StringDatabase.GetLocalizedString(LocTable, key);
        }

        private void OnPlayerNameChanged(string value)
        {
            if (profileName != null) profileName.text = value;
            if (avatarInitial != null && value.Length > 0)
            {
                avatarInitial.text = value[0].ToString().ToUpper();
            }
        }

        private void OnXpProgressChanged(float progress)
        {
            if (xpFill != null)
            {
                xpFill.style.width = Length.Percent(Mathf.Clamp01(progress) * 100f);
            }
        }

        private void OnLevelChanged(string value)
        {
            if (xpLv != null) xpLv.text = value;
        }

        private void OnXpTextChanged(string value)
        {
            if (xpText != null) xpText.text = value;
        }

        private void OnQuestDescChanged(string value)
        {
            if (questDesc != null) questDesc.text = value;
        }

        private void OnQuestSubChanged(string value)
        {
            if (questSub != null) questSub.text = value;
        }

        private void OnQuestProgressChanged(float progress)
        {
            if (questProgressFill != null)
            {
                // Mirror the XP bar idiom. The width transition (USS) animates the change.
                questProgressFill.style.width = Length.Percent(Mathf.Clamp01(progress) * 100f);
            }
        }

        private void OnQuestProgressRatioChanged(string value)
        {
            if (questProgressRatio != null) questProgressRatio.text = value;
        }

        // Rebuild the reward chip row from the VM-resolved list. The VM owns the reward
        // Texture2Ds (IItemIconService cache); the View only assigns backgroundImage and
        // never loads or destroys a texture.
        private void OnQuestRewardsChanged(IReadOnlyList<QuestRewardVm> rewards)
        {
            if (questRewards == null) return;
            questRewards.Clear();
            if (rewards == null) return;

            foreach (QuestRewardVm reward in rewards)
            {
                // The shared item-icon with ONLY the grade-glow background (item-icon--bg —
                // a subtle wash lighter than the grade color), no dark tile, the bottom
                // grade bar, and the reward amount rendered INSIDE it (bottom-right).
                ItemIconView icon = new ItemIconView();
                icon.AddToClassList("item-icon--bg");
                icon.AddToClassList("main-hud__quest-reward-icon");
                icon.Bind(reward.Icon, reward.Grade, reward.Amount,
                    enhanceLevel: 0, showQuantity: true, compact: true);
                questRewards.Add(icon);
            }
        }

        // Drives the completable/terminal visual treatment: reward reveal, green marker,
        // "퀘스트 완료" cap label, full green bar, and the glow-pulse loop. Completable and
        // Terminal both show the "complete" look; only Completable pulses (it is the
        // actionable claim state — Terminal is already claimed).
        private void OnQuestPhaseChanged(EQuestPhase phase)
        {
            currentQuestPhase = phase;
            // Claiming keeps the completed look (chest / green bar / revealed rewards) so the
            // claim burst plays over the completed card instead of a reverted in-progress one.
            bool complete = phase == EQuestPhase.Completable
                || phase == EQuestPhase.Terminal
                || phase == EQuestPhase.Claiming;
            bool claimable = phase == EQuestPhase.Completable;

            if (questRewards != null)
            {
                questRewards.EnableInClassList("main-hud__quest-rewards--revealed", complete);
            }

            // Marker swap: diamond dot (in-progress) <-> reward chest (completable/terminal),
            // mirroring the reference's iconSwap.
            if (questDot != null)
            {
                questDot.style.display = complete ? DisplayStyle.None : DisplayStyle.Flex;
            }
            if (questChest != null)
            {
                questChest.style.display = complete ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (questProgressFill != null)
            {
                questProgressFill.EnableInClassList("main-hud__quest-progress-fill--full", complete);
            }
            if (questTitle != null)
            {
                questTitle.EnableInClassList("main-hud__quest-title--complete", complete);
                questTitle.text = complete ? ResolveCompleteLabel() : defaultQuestTitle;
            }

            // Blinking "tap to claim" hint — shown only while claimable (Terminal is already
            // claimed, so it hides).
            if (questTapHint != null)
            {
                questTapHint.style.display = claimable ? DisplayStyle.Flex : DisplayStyle.None;
                if (claimable)
                {
                    questTapHint.text = ResolveTapHintLabel();
                }
            }

            // Pulse (chest scale + tap-hint blink) runs only while claimable.
            if (claimable)
            {
                StartQuestGlow();
            }
            else
            {
                StopQuestGlow();
            }
        }

        // Resolve the completable cap label from the CommonUI table. The Loc_Quest_Complete
        // entry must be authored in the table (a localization data task outside this code).
        // Until it exists, Unity returns an empty/"No translation found" placeholder — fall
        // back to the design-time cap so the HUD never shows that placeholder. The green
        // marker + full bar + revealed rewards still signal completion meanwhile.
        // The completable cap label ("퀘스트 완료"). Falls back to the design-time cap if the
        // CommonUI entry is missing, so the HUD never shows a placeholder.
        private string ResolveCompleteLabel()
        {
            return ResolveLoc(LocQuestComplete, defaultQuestTitle);
        }

        // The blinking tap-to-claim hint ("▸ 탭하여 보상 받기"). Falls back to an English label
        // if the CommonUI entry is missing.
        private string ResolveTapHintLabel()
        {
            return ResolveLoc(LocQuestTapToClaim, "▸ Tap to claim");
        }

        // Resolve a CommonUI key, returning the fallback when the entry is unauthored (Unity
        // returns an empty / "No translation found" placeholder for a missing key).
        private string ResolveLoc(string key, string fallback)
        {
            string label = LocalizationSettings.StringDatabase.GetLocalizedString(LocTable, key);
            if (string.IsNullOrEmpty(label) || label.Contains("No translation"))
            {
                return fallback;
            }
            return label;
        }

        // Begin (or resume) the completable pulse. The recurring schedule lives on the always-
        // visible quest root (the chest itself toggles display). Each tick pulses the chest
        // scale and blinks the tap-hint opacity; their USS transitions smooth each toggle
        // (Tier-2 glow — USS has no looping @keyframes).
        private void StartQuestGlow()
        {
            if (questRoot == null) return;
            if (glowSchedule != null)
            {
                glowSchedule.Resume();
                return;
            }
            glowSchedule = questRoot.schedule.Execute(() =>
            {
                glowPulseOn = !glowPulseOn;
                if (questChest != null)
                {
                    questChest.EnableInClassList("main-hud__quest-chest--pulse", glowPulseOn);
                }
                if (questTapHint != null)
                {
                    questTapHint.EnableInClassList("main-hud__quest-tap-hint--dim", glowPulseOn);
                }
            }).Every(GlowPulseMs);
        }

        // Pause the pulse and clear the pulse classes. Called when the quest leaves the
        // Completable phase and on Teardown so no scheduled item outlives the section.
        private void StopQuestGlow()
        {
            glowSchedule?.Pause();
            glowPulseOn = false;
            if (questChest != null)
            {
                questChest.EnableInClassList("main-hud__quest-chest--pulse", false);
            }
            if (questTapHint != null)
            {
                questTapHint.EnableInClassList("main-hud__quest-tap-hint--dim", false);
            }
        }

        // Idle auto-trigger handler: highlight the quest section itself (never claim/guide directly)
        // — the player taps the highlighted section to proceed, which routes back through
        // OnQuestClicked below.
        private void OnIdleTriggered()
        {
            // While visiting a friend's homestead the Quest section still SHOWS the player's own
            // progress, but we do NOT auto-surface the idle quest-hint: the player is not pursuing
            // their own quests in a friend's yard, so an idle nudge there would be noise. Suppress
            // only the auto-hint (the section itself stays visible via the visitor chrome set).
            if (friendVisitState != null && friendVisitState.IsVisiting)
            {
                return;
            }
            mainQuestGuideService.RequestQuestSectionHint();
        }

        // Claim on click when completable (AC-2); otherwise open the MainQuestGuide highlight
        // (AC-3) from a settled InProgress quest only.
        private void OnQuestClicked()
        {
            if (viewModel.QuestPhase.Value == EQuestPhase.Completable)
            {
                ClaimAndAnimateAsync().Forget();
                return;
            }
            // Guide only from a settled InProgress quest: during the ~1s claim swap (Claiming
            // phase) trackStore.MainQuest has already advanced, so a re-tap would open the NEXT
            // quest's guide over the swap animation. Terminal is covered by RequestGuide's own
            // null/rewarded no-op.
            if (viewModel.QuestPhase.Value != EQuestPhase.InProgress)
            {
                return;
            }
            mainQuestGuideService.RequestGuide();
        }

        private async UniTaskVoid ClaimAndAnimateAsync()
        {
            bool claimed = await viewModel.ClaimMainQuestAsync();
            if (!claimed)
            {
                return;
            }
            // Claim succeeded — the server has already advanced the quest; the swap sequence
            // (which calls the VM's OnClaimAnimationFinished) must run or the next quest
            // stays suppressed. The quest.html SVG burst (PlayClaimBurstAsync) is staged but
            // deliberately NOT in the flow — deferred until the slide swap passes visual
            // review; when re-enabled it runs before this call, with the swap in a finally.
            AnimateQuestSwapAsync().Forget();
        }

        // Content-swap transition (replaces the old in-place jump cut): the completed card
        // slides left + fades out, the VM swaps in the next quest behind the blank, then the
        // card slides in from the right. Driven here — not in the VM — because the VM's
        // 0.5 s reveal delay (OnClaimAnimationFinished → ShowNextQuestAfterDelayAsync) is the
        // only render trigger, so the View brackets it with the out/in classes.
        private async UniTaskVoid AnimateQuestSwapAsync()
        {
            if (questRoot == null)
            {
                viewModel.OnClaimAnimationFinished();
                return;
            }
            bool revealed = false;
            try
            {
                questRoot.AddToClassList("main-hud__quest--swap-out");
                await UniTask.Delay(SwapOutMs);
                // VM reveals the advanced quest 500 ms from here — while the card is blank.
                revealed = true;
                viewModel.OnClaimAnimationFinished();
                await UniTask.Delay(SwapBlankMs);
                // Jump (transition-less) to the right-side start pose, then release it with
                // the transition class so the new content glides in.
                questRoot.RemoveFromClassList("main-hud__quest--swap-out");
                questRoot.AddToClassList("main-hud__quest--swap-prep");
                await UniTask.Yield();
                await UniTask.Yield();
                questRoot.AddToClassList("main-hud__quest--swap-in");
                questRoot.RemoveFromClassList("main-hud__quest--swap-prep");
                await UniTask.Delay(SwapInMs);
            }
            finally
            {
                // Self-heal on any teardown/exception mid-sequence: never leave the card in a
                // translated/transparent pose, and never strand the VM's render suppression —
                // if the sequence died before the reveal call (e.g. the first Delay was
                // interrupted by teardown), fire it here so suppression always clears.
                if (!revealed)
                {
                    viewModel.OnClaimAnimationFinished();
                }
                questRoot.RemoveFromClassList("main-hud__quest--swap-out");
                questRoot.RemoveFromClassList("main-hud__quest--swap-prep");
                questRoot.RemoveFromClassList("main-hud__quest--swap-in");
            }
        }

        // Claim celebration, ported from the original quest.html design: SVG icon particles
        // burst radially from the quest marker while the reward amounts float up and fade.
        // USS has no looping keyframes, so each particle gets its randomized duration as an
        // INLINE transition-duration and animates start→target via one class + style write
        // after a layout frame.
        private async UniTask PlayClaimBurstAsync()
        {
            if (questRoot == null)
            {
                return;
            }

            questRoot.AddToClassList("main-hud__quest--claim-flash");

            // Burst origin = the marker (the chest at claim time), in questRoot space.
            Vector2 origin = new Vector2(24f, 24f);
            VisualElement marker =
                questChest != null && questChest.resolvedStyle.display == DisplayStyle.Flex
                    ? questChest
                    : questDot;
            if (marker != null && marker.worldBound.width > 0.5f)
            {
                origin = questRoot.WorldToLocal(marker.worldBound.center);
            }

            var fxElements = new List<VisualElement>(BurstParticleCount + 4);
            var targets = new List<(VisualElement el, Vector2 d, float sc, float rot)>(
                BurstParticleCount);
            float maxDurMs = 0f;

            for (int i = 0; i < BurstParticleCount; i++)
            {
                float angle = (Mathf.PI * 2f * i) / BurstParticleCount
                    + UnityEngine.Random.value * 0.5f;
                float dist = BurstBaseDistancePx + UnityEngine.Random.value * BurstRandDistancePx;
                var delta = new Vector2(
                    Mathf.Cos(angle) * dist,
                    Mathf.Sin(angle) * dist - BurstUpwardBiasPx);
                float scale = 0.6f + UnityEngine.Random.value * 0.8f;
                float rotation = (UnityEngine.Random.value * 2f - 1f) * 360f;
                float durMs = BurstBaseDurMs + UnityEngine.Random.value * BurstRandDurMs;
                maxDurMs = Mathf.Max(maxDurMs, durMs);

                var particle = new VisualElement();
                particle.AddToClassList("main-hud__quest-burst-particle");
                particle.pickingMode = PickingMode.Ignore;
                if (burstIcons != null && burstIcons.Count > 0)
                {
                    VectorImage icon = burstIcons[i % burstIcons.Count];
                    if (icon != null)
                    {
                        particle.style.backgroundImage = new StyleBackground(icon);
                    }
                }
                particle.style.left = origin.x - ParticleSizePx * 0.5f;
                particle.style.top = origin.y - ParticleSizePx * 0.5f;
                particle.style.scale = new Scale(new Vector3(0.2f, 0.2f, 1f));
                particle.style.transitionDuration = new List<TimeValue>
                {
                    new TimeValue(durMs, TimeUnit.Millisecond),
                };
                questRoot.Add(particle);
                fxElements.Add(particle);
                targets.Add((particle, delta, scale, rotation));
            }

            // Reward floaters: icon + "+amount", rising and fading with a per-chip stagger.
            IReadOnlyList<QuestRewardVm> rewards = viewModel.QuestRewards.Value;
            var floaters = new List<VisualElement>(rewards?.Count ?? 0);
            if (rewards != null)
            {
                for (int i = 0; i < rewards.Count; i++)
                {
                    QuestRewardVm reward = rewards[i];
                    var floater = new VisualElement();
                    floater.AddToClassList("main-hud__quest-floater");
                    floater.pickingMode = PickingMode.Ignore;
                    floater.style.left = origin.x - 8f + i * 70f;
                    floater.style.top = origin.y + 14f;
                    floater.style.transitionDelay = new List<TimeValue>
                    {
                        new TimeValue(i * FloaterStaggerMs, TimeUnit.Millisecond),
                    };

                    var icon = new VisualElement();
                    icon.AddToClassList("main-hud__quest-floater-icon");
                    icon.pickingMode = PickingMode.Ignore;
                    if (reward.Icon != null)
                    {
                        icon.style.backgroundImage = new StyleBackground(reward.Icon);
                    }
                    floater.Add(icon);

                    var amount = new StrokeFillLabel();
                    amount.AddToClassList("main-hud__quest-floater-amount");
                    amount.pickingMode = PickingMode.Ignore;
                    amount.text = "+" + NumberFormatter.FormatThousands(reward.Amount);
                    floater.Add(amount);

                    questRoot.Add(floater);
                    fxElements.Add(floater);
                    floaters.Add(floater);
                }
            }

            // One layout frame at the start pose, then write the targets so the inline
            // transitions carry every element out (same idiom as the tray/screen swaps).
            await UniTask.Yield();
            await UniTask.Yield();

            foreach ((VisualElement el, Vector2 d, float sc, float rot) in targets)
            {
                el.style.translate = new Translate(d.x, d.y);
                el.style.scale = new Scale(new Vector3(sc, sc, 1f));
                el.style.rotate = new Rotate(rot);
                el.style.opacity = 0f;
            }
            foreach (VisualElement floater in floaters)
            {
                floater.style.translate = new Translate(0f, -46f);
                floater.style.opacity = 0f;
            }

            int totalMs = Mathf.Max(
                (int)maxDurMs,
                FloaterDurMs + (floaters.Count > 0 ? (floaters.Count - 1) * FloaterStaggerMs : 0));
            await UniTask.Delay(totalMs + 80);

            foreach (VisualElement el in fxElements)
            {
                el.RemoveFromHierarchy();
            }
            questRoot.RemoveFromClassList("main-hud__quest--claim-flash");
        }

        // Force-hide / reveal the whole quest section (cap + marker + bar + rewards). Driven by
        // QuestHudSectionState via the VM during the MQ1 No.1 pre-dialogue window. Toggles the
        // main-hud__quest--section-hidden CLASS (display:none), NOT an inline style.display:
        // questRoot has a SECOND visibility owner — HudChromeView toggles the shared `.hidden`
        // class by the HudChromeSet.Quest flag, so a focused overlay (Mail/Inn) that declares
        // HudChromeSet.None hides the quest. An inline style.display here would win over that
        // `.hidden` class (inline beats USS class), leaking an active quest over the overlay.
        // Using a class keeps both owners as display:none so "hide wins" under either. (Same
        // multi-writer hazard ChatSection avoids by being the chat bar's single writer.)
        private void OnQuestSectionHiddenChanged(bool hidden)
        {
            questRoot?.EnableInClassList("main-hud__quest--section-hidden", hidden);
        }

        // RedDot on the mail button — shown while any mail is unread. Same shared `.hidden`
        // utility toggle the ocean red-dot uses; the badge reuses the same icon-red-dot.png.
        private void OnMailRedDotChanged(bool visible)
        {
            mailRedDot?.EnableInClassList("hidden", !visible);
        }

        // RedDot on the friend button — shown while there is at least one received friend request.
        // Identical shape to OnMailRedDotChanged: a pure `.hidden` class toggle driven by
        // MainViewModel.IsFriendRedDotVisible, reusing the same icon-red-dot.png badge.
        private void OnFriendRedDotChanged(bool visible)
        {
            friendRedDot?.EnableInClassList("hidden", !visible);
        }

        private void OnExpandRowOpenChanged(bool isOpen)
        {
            if (expandRow != null)
            {
                expandRow.EnableInClassList("hidden", !isOpen);
            }
            if (unfoldLabel != null)
            {
                string key = isOpen ? "Loc_Top_Close" : "Loc_Top_Unfold";
                unfoldLabel.text = LocalizationSettings.StringDatabase.GetLocalizedString(LocTable, key);
            }
            if (unfoldButton != null)
            {
                unfoldButton.EnableInClassList("main-hud__circle-btn--flipped", isOpen);
            }
        }

        // Crew has no wired action yet; the unlock binder still gates its visibility and toasts a
        // locked-but-visible tap. This is the no-op the binder runs when it unlocks.
        private static void NoOp()
        {
        }

        // Open the 함대 편성(FleetPopup) from the top-right fleet button — no focus ship, so the
        // popup restores its last selection / a sensible default. Run only when unlocked (the
        // UnlockBinder gates this handler; a locked-but-visible tap toasts instead).
        private void OpenFleetPopup()
        {
            fleetPopupFactory?.Open();
        }

        // Open the 거래소 HUD (a focused overlay like Mail) from the top-right auction button.
        private void OpenAuctionHud()
        {
            auctionHudService?.Open();
        }

        // Open the 길드 HUD (a focused overlay like 거래소/Mail) from the top-right guild button.
        private void OpenGuildHud()
        {
            guildHudService?.Open();
        }

        // Open the 친구 팝업(FriendPopupView) from the top-right friend button. Parameterless
        // PopupFactory — .Open() lazily caches the view instance and shows it. Direct-wired with no
        // unlock gate, mirroring OpenGuildHud.
        private void OpenFriendPopup()
        {
            friendPopupFactory?.Open();
        }
    }
}
