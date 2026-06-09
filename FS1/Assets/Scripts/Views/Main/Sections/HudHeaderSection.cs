using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using FS1.Core.UI;
using FS1.ViewModels.Main;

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

        // Number of spark elements in the claim burst (Tier-2; kept in [8,12]).
        private const int ClaimSparkCount = 10;
        // Claim burst spark spread radius (px) and animation duration (ms).
        private const float ClaimSparkRadius = 60f;
        private const int ClaimBurstMs = 620;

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
        private Button invenButton;
        private Button extraMenuButton;

        private VisualElement expandRow;
        private StrokeFillLabel unfoldLabel;
        private StrokeFillLabel companionLabel;
        private StrokeFillLabel skillLabel;
        private StrokeFillLabel eventLabel;
        private StrokeFillLabel mailLabel;
        private StrokeFillLabel invenLabel;
        private StrokeFillLabel menuLabel;

        public HudHeaderSection(VisualElement root, MainViewModel viewModel)
            : base(root, viewModel)
        {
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
            invenButton = root.Q<Button>("main-hud__inven-button");
            extraMenuButton = root.Q<Button>("main-hud__extra-menu-button");

            expandRow = root.Q<VisualElement>("main-hud__expand-row");
            unfoldLabel = root.Q<StrokeFillLabel>("main-hud__unfold-label");
            companionLabel = root.Q<StrokeFillLabel>("main-hud__companion-label");
            skillLabel = root.Q<StrokeFillLabel>("main-hud__skill-label");
            eventLabel = root.Q<StrokeFillLabel>("main-hud__event-label");
            mailLabel = root.Q<StrokeFillLabel>("main-hud__mail-label");
            invenLabel = root.Q<StrokeFillLabel>("main-hud__inven-label");
            menuLabel = root.Q<StrokeFillLabel>("main-hud__menu-label");
        }

        private void BindEvents()
        {
            if (unfoldButton != null) unfoldButton.clicked += viewModel.OnUnfoldClicked;
            if (eventButton != null) eventButton.clicked += viewModel.OnEventClicked;
            if (mailButton != null) mailButton.clicked += viewModel.OnMailClicked;
            if (invenButton != null) invenButton.clicked += viewModel.OnInvenClicked;
            if (extraMenuButton != null) extraMenuButton.clicked += viewModel.ToggleMenu;

            viewModel.PlayerName.ValueChanged += OnPlayerNameChanged;
            viewModel.XpProgress.ValueChanged += OnXpProgressChanged;
            viewModel.QuestDesc.ValueChanged += OnQuestDescChanged;
            viewModel.QuestSub.ValueChanged += OnQuestSubChanged;
            viewModel.QuestProgress.ValueChanged += OnQuestProgressChanged;
            viewModel.QuestProgressRatio.ValueChanged += OnQuestProgressRatioChanged;
            viewModel.QuestRewards.ValueChanged += OnQuestRewardsChanged;
            viewModel.QuestPhase.ValueChanged += OnQuestPhaseChanged;
            viewModel.IsExpandRowOpen.ValueChanged += OnExpandRowOpenChanged;
            viewModel.IsQuestSectionHidden.ValueChanged += OnQuestSectionHiddenChanged;

            // Claim on click. Clickable (down+up on the same element) gives true click
            // semantics so a press-then-drag does not fire an accidental reward claim.
            if (questRoot != null)
            {
                questClickable = new Clickable(OnQuestClicked);
                questRoot.AddManipulator(questClickable);
            }
        }

        private void UnbindEvents()
        {
            if (unfoldButton != null) unfoldButton.clicked -= viewModel.OnUnfoldClicked;
            if (eventButton != null) eventButton.clicked -= viewModel.OnEventClicked;
            if (mailButton != null) mailButton.clicked -= viewModel.OnMailClicked;
            if (invenButton != null) invenButton.clicked -= viewModel.OnInvenClicked;
            if (extraMenuButton != null) extraMenuButton.clicked -= viewModel.ToggleMenu;

            viewModel.PlayerName.ValueChanged -= OnPlayerNameChanged;
            viewModel.XpProgress.ValueChanged -= OnXpProgressChanged;
            viewModel.QuestDesc.ValueChanged -= OnQuestDescChanged;
            viewModel.QuestSub.ValueChanged -= OnQuestSubChanged;
            viewModel.QuestProgress.ValueChanged -= OnQuestProgressChanged;
            viewModel.QuestProgressRatio.ValueChanged -= OnQuestProgressRatioChanged;
            viewModel.QuestRewards.ValueChanged -= OnQuestRewardsChanged;
            viewModel.QuestPhase.ValueChanged -= OnQuestPhaseChanged;
            viewModel.IsExpandRowOpen.ValueChanged -= OnExpandRowOpenChanged;
            viewModel.IsQuestSectionHidden.ValueChanged -= OnQuestSectionHiddenChanged;

            if (questRoot != null && questClickable != null)
            {
                questRoot.RemoveManipulator(questClickable);
                questClickable = null;
            }
        }

        private void RefreshInitial()
        {
            OnPlayerNameChanged(viewModel.PlayerName.Value);
            OnXpProgressChanged(viewModel.XpProgress.Value);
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
            SetLabel(companionLabel, "Loc_Top_Companion");
            SetLabel(skillLabel, "Loc_Top_Skill");
            SetLabel(eventLabel, "Loc_Top_Event");
            SetLabel(mailLabel, "Loc_Top_Mail");
            SetLabel(invenLabel, "Loc_Top_Inven");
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
                VisualElement chip = new VisualElement();
                chip.AddToClassList("main-hud__quest-reward-chip");
                chip.pickingMode = PickingMode.Ignore;

                VisualElement icon = new VisualElement();
                icon.AddToClassList("main-hud__quest-reward-icon");
                icon.pickingMode = PickingMode.Ignore;
                if (reward.Icon != null)
                {
                    icon.style.backgroundImage = new StyleBackground(reward.Icon);
                }
                chip.Add(icon);

                StrokeFillLabel amount = new StrokeFillLabel();
                amount.AddToClassList("main-hud__quest-reward-amount");
                amount.pickingMode = PickingMode.Ignore;
                amount.text = reward.Amount.ToString("N0");
                chip.Add(amount);

                questRewards.Add(chip);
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

        // Claim on click — only when completable (AC6: in-progress / claiming / terminal
        // clicks are no-ops, so no reward request fires).
        private void OnQuestClicked()
        {
            if (viewModel.QuestPhase.Value != EQuestPhase.Completable)
            {
                return;
            }
            ClaimAndAnimateAsync().Forget();
        }

        private async UniTaskVoid ClaimAndAnimateAsync()
        {
            bool claimed = await viewModel.ClaimMainQuestAsync();
            if (!claimed)
            {
                return;
            }
            // Claim succeeded — the server has already advanced the quest, so the next quest
            // MUST still be revealed even if the burst animation throws. The finally
            // guarantees the VM's 0.5s reveal runs (otherwise suppression would stick and the
            // section would freeze for the session). The VM reveals 0.5s after this (AC5).
            try
            {
                await PlayClaimBurstAsync();
            }
            finally
            {
                viewModel.OnClaimAnimationFinished();
            }
        }

        // Tier-2 claim celebration: a brief card flash/scale plus a radial spark burst from
        // the marker. Sparks animate outward via USS transitions (USS has no @keyframes);
        // the count is fixed at ClaimSparkCount (kept in [8,12]).
        private async UniTask PlayClaimBurstAsync()
        {
            if (questRoot == null)
            {
                return;
            }

            questRoot.AddToClassList("main-hud__quest--claim-flash");

            List<VisualElement> sparks = new List<VisualElement>(ClaimSparkCount);
            for (int i = 0; i < ClaimSparkCount; i++)
            {
                VisualElement spark = new VisualElement();
                spark.AddToClassList("main-hud__quest-spark");
                spark.pickingMode = PickingMode.Ignore;
                questRoot.Add(spark);
                sparks.Add(spark);
            }

            // Let the sparks lay out at their origin before transitioning, so each animates
            // from the center outward instead of snapping to the target.
            await UniTask.Yield();

            for (int i = 0; i < sparks.Count; i++)
            {
                float angle = (Mathf.PI * 2f * i) / sparks.Count;
                float dx = Mathf.Cos(angle) * ClaimSparkRadius;
                float dy = Mathf.Sin(angle) * ClaimSparkRadius;
                VisualElement spark = sparks[i];
                spark.style.translate = new Translate(dx, dy);
                spark.style.scale = new Scale(new Vector3(0.4f, 0.4f, 1f));
                spark.style.opacity = 0f;
            }

            await UniTask.Delay(ClaimBurstMs);

            foreach (VisualElement spark in sparks)
            {
                spark.RemoveFromHierarchy();
            }
            questRoot.RemoveFromClassList("main-hud__quest--claim-flash");
        }

        // Force-hide / reveal the whole quest section (cap + marker + bar + rewards). Driven by
        // QuestHudSectionState via the VM during the MQ1 No.1 pre-dialogue window. Uses
        // style.display (not opacity) so the hidden section neither renders nor takes clicks.
        private void OnQuestSectionHiddenChanged(bool hidden)
        {
            if (questRoot != null)
            {
                questRoot.style.display = hidden ? DisplayStyle.None : DisplayStyle.Flex;
            }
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
    }
}
