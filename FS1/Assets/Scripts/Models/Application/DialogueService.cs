using System;
using FS1.Cms;
using FS1.ViewModels.Dialogue;
using FS1.Views.Dialogue;
using UnityEngine;
using VContainer;

namespace FS1.Models.Application
{
    /// <summary>
    /// The brain of the dialogue overlay: a pure-C# Application Service owning the entire
    /// advance/close state machine, the exactly-once <c>onClosed</c> guard, and the modal
    /// gameplay-input toggle. It is deliberately frame-agnostic (no <c>UnityEngine.Time</c>)
    /// so the EditMode state-machine test can drive it directly against mocked dependencies;
    /// the same-frame click+key dedupe lives in the View instead.
    ///
    /// View interaction goes through the narrow <see cref="IDialogueView"/> render port,
    /// resolved lazily at Open/Advance/Close time via <see cref="IObjectResolver"/>. (There is
    /// no Service↔View cycle — the View depends only on IAssetLoader and never names this type;
    /// the lazy resolve simply defers View resolution past boot so this lazy-singleton Service's
    /// construction never forces or depends on the prefab-instantiation order.) The Service hands
    /// the View its <see cref="Advance"/> method as a plain <see cref="Action"/>, keeping the
    /// View→Service dependency one-way (CLIENT_RULE §10.2).
    /// </summary>
    public sealed class DialogueService : IDialogueService
    {
        // Multi-key GameplayInputBlockState key for this overlay (CLIENT_RULE multi-key
        // blocker pattern). Distinct from other UIs' keys so concurrent blockers compose.
        private const string BlockerKey = "Dialogue";

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // Editor/dev-only diagnostic seam: incremented at the top of Open(). The MQ1 cinematic
        // cancel-path regression test (Editor/Diagnostics) resets this to 0, drives a
        // Home→Ocean transition mid-cinematic, and asserts it stays 0 — i.e. the MQ1 dialogue
        // does NOT open on the now-Ocean scene after the presentation is cancelled. Compiled out
        // of release/Steam player builds; never read by production code.
        public static int OpenCallCount;
#endif

        private readonly ICmsProvider cms;
        private readonly IGameplayInputBlockState inputBlock;

        // Lazy View resolve — the overlay prefab is eager-resolved hidden at boot, so by the
        // time Open() runs the instance exists and its Start() has cached its root element.
        // Resolving here (not ctor-injecting the View) keeps this lazy-singleton Service's
        // construction independent of prefab-instantiation order at boot. (No Service↔View cycle
        // exists: the View never depends on the Service — it only holds an Action delegate.)
        private readonly IObjectResolver resolver;

        private int currentNo;
        private int endNo;
        private Action onClosed;
        private bool isOpen;
        private bool closedFired;

        public DialogueService(
            ICmsProvider cms,
            IGameplayInputBlockState inputBlock,
            IObjectResolver resolver)
        {
            this.cms = cms;
            this.inputBlock = inputBlock;
            this.resolver = resolver;
        }

        public void Open(int startNo, int endNo, Action onClosed)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            OpenCallCount++;
#endif
            // If a prior session is still open (a non-console caller re-opens without closing),
            // close it FIRST so its onClosed fires exactly once — Close() still sees the current
            // this.onClosed and releases the modal block — before we re-arm for the new session.
            if (isOpen)
            {
                Close();
            }

            // A fresh Open re-arms the once-guard for this session's callback. Store it before
            // the invalid-open early-out so that path still fires exactly once.
            this.onClosed = onClosed;
            closedFired = false;

            // Invalid open: start past end, or no row at start. Fire the callback once, show
            // nothing, and never block input — otherwise we would strand the player behind a
            // modal that never actually opened.
            if (startNo > endNo || !cms.ContainsDialogue(startNo))
            {
                Debug.LogWarning(
                    $"[DialogueService] Invalid open (start={startNo}, end={endNo}); " +
                    "firing onClosed without display.");
                FireClosedOnce();
                return;
            }

            this.endNo = endNo;
            currentNo = startNo;
            isOpen = true;
            BlockInput(true);

            // Show renders startNo exactly once and stores the advance delegate. Advance only
            // ever renders SUBSEQUENT rows, so row startNo is never double-rendered. Guard the
            // present call: if the View can't show (e.g. it was resolved before its Start ran),
            // roll the modal block back and fire onClosed so the player is never stranded behind
            // an invisible modal with no overlay (soft-lock).
            try
            {
                ResolveView().Show(Advance, Close, BuildRow(currentNo));
            }
            catch (Exception e)
            {
                Debug.LogError($"[DialogueService] Failed to present dialogue overlay: {e}");
                isOpen = false;
                BlockInput(false);
                FireClosedOnce();
            }
        }

        /// <summary>
        /// Advances to the next row, or closes if this was the last row / the next row is
        /// absent. Passed to the View as an <see cref="Action"/>; the View raises it on
        /// click / Space / Enter (already coalesced to ≤1 per frame in the View, so this stays
        /// frame-agnostic and needs no re-entrancy guard beyond <see cref="isOpen"/>).
        /// </summary>
        public void Advance()
        {
            if (!isOpen)
            {
                return;
            }

            int next = currentNo + 1;
            // Close when we have shown the last row, would step past end, or the next No is
            // absent from CMS (e.g. a gap in Dialogue.csv such as the missing No 13).
            if (currentNo == endNo || next > endNo || !cms.ContainsDialogue(next))
            {
                Close();
                return;
            }

            currentNo = next;
            ResolveView().Render(BuildRow(currentNo));
        }

        public void Close()
        {
            if (!isOpen)
            {
                return;
            }

            // Clear isOpen FIRST so a re-entrant Advance() triggered during teardown
            // short-circuits at the !isOpen guard (spec: ignore input during teardown).
            isOpen = false;
            BlockInput(false);
            ResolveView().Hide();
            FireClosedOnce();
        }

        private IDialogueView ResolveView()
        {
            return resolver.Resolve<IDialogueView>();
        }

        // Builds the per-row presentation DTO from one CmsDialogueRow + crew lookups. The
        // active speaker (IsSpeakerLeft) supplies the name tab; both sides supply portrait
        // addresses (null = render no portrait, supporting 1-person rows). Shake passes
        // through raw (0/1/2/3) — the View interprets and animates it.
        private DialogueViewModel BuildRow(int no)
        {
            CmsDialogueRow row = cms.GetDialogue(no);
            int leftNo = row.LeftCrewNo;
            int rightNo = row.RightCrewNo;
            CmsCrewRow leftCrew = ResolveCrew(leftNo);
            CmsCrewRow rightCrew = ResolveCrew(rightNo);
            bool isLeft = row.IsSpeakerLeft;
            CmsCrewRow active = isLeft ? leftCrew : rightCrew;

            // Crew display name lives on the linked Item (Crew has no Name field) — the proven
            // MailHudViewModel pattern: crew.ItemNoRow.Name.
            string activeName = active?.ItemNoRow?.Name;

            return new DialogueViewModel(
                isSpeakerLeft: isLeft,
                activeName: activeName,
                content: row.Content,
                leftPortraitAddress: leftCrew?.Sprite,
                rightPortraitAddress: rightCrew?.Sprite,
                leftCrewNo: leftNo,
                rightCrewNo: rightNo,
                shake: row.Shake);
        }

        // 0 or a missing CrewNo → no crew on that side (1-person dialogue support).
        private CmsCrewRow ResolveCrew(int no)
        {
            if (no == 0 || !cms.ContainsCrew(no))
            {
                return null;
            }
            return cms.GetCrew(no);
        }

        // Movement + shortcut blockers only. NOT SetCameraDragForce — that FORCES camera-drag
        // mode rather than blocking input. Paired true-on-Open / false-on-every-close-path so
        // the modal block is always released.
        private void BlockInput(bool on)
        {
            inputBlock.SetMovementBlocker(BlockerKey, on);
            inputBlock.SetShortcutBlocker(BlockerKey, on);
        }

        // Fires onClosed at most once per Open session. Null the field before invoking so a
        // re-entrant call from inside the callback cannot fire it again.
        private void FireClosedOnce()
        {
            if (closedFired)
            {
                return;
            }
            closedFired = true;
            Action cb = onClosed;
            onClosed = null;
            cb?.Invoke();
        }
    }
}
