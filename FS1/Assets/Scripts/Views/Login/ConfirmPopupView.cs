using Cysharp.Threading.Tasks;
using FS1.Core.Popup;
using FS1.Models.Application;
using UnityEngine;
using UnityEngine.UIElements;

namespace FS1.Views.Login
{
    /// <summary>
    /// General-purpose two-button confirmation popup, openable from any scene
    /// (Login / Homestead / Ocean) through <see cref="Factories.ConfirmPopupFactory"/>.
    /// Reproduces the dark "CONFIRM REQUIRED" band design: a gold tag, a question
    /// line (auto-shrunk to fit two lines), and two action buttons.
    /// </summary>
    /// <remarks>
    /// Await-based outcome: <see cref="OpenAsync"/> returns the base
    /// <c>UniTask&lt;bool&gt;</c> — <c>true</c> on confirm, <c>false</c> on cancel,
    /// backdrop, back/ESC, or destroy. The confirm/cancel result rides entirely on
    /// <see cref="PopupViewBase"/>'s <c>resultSource</c> (set via
    /// <c>SetResult(true)</c> on confirm; the base's <c>RequestClose</c> sets
    /// <c>false</c> for every other close). The view holds NO caller callbacks — the
    /// ergonomic <c>Action</c> callback surface lives one layer up in
    /// <see cref="Factories.ConfirmPopupFactory"/>, which bridges this await result
    /// to <c>onConfirm</c>/<c>onCancel</c>. This keeps the single outcome bit in one
    /// place (the base) instead of re-deriving it here.
    ///
    /// Inherits <see cref="PopupViewBase"/> (which implements <see cref="IPopupView"/>
    /// and owns the backdrop/panel contract, registration with <c>PopupManager</c>,
    /// the dimmed background, and the await lifecycle — including cancelling a stale
    /// awaiter on re-open and on destroy). The dim wash is the shared
    /// <c>.popup__backdrop</c> from common.uss used as-is.
    ///
    /// <see cref="OpenAcknowledgeAsync"/> is the single-button notice variant (the
    /// cancel button is hidden); it uses the same await mechanism and its result is
    /// ignored by callers.
    /// </remarks>
    [RequireComponent(typeof(UIDocument))]
    public sealed class ConfirmPopupView : PopupViewBase
    {
        // Fixed decorative tag shown above the question in the normal confirm flow.
        // The acknowledge variant overrides it with its heading (e.g. "Update Required").
        private const string DefaultTag = "CONFIRM REQUIRED";
        private const string DefaultConfirmText = "확인";
        private const string DefaultCancelText = "취소";
        private const string DefaultAcknowledgeText = "OK";

        // Quest-tracking visibility seam (CLIENT_RULE §13 / EUiView): publish this shared confirm
        // popup's open/close to PopupVisibilityState so the MQ9 guide can resolve its
        // return-home-confirm-open stage from App State. Shared by every confirm prompt, but the MQ9
        // step only reads it in its Ocean + MQ9-active context, where the only confirm shown is the
        // 귀항 confirm — so the shared key never collides there.
        protected override EUiView? ViewKey => EUiView.ConfirmPopup;

        // Question auto-fit bounds. The box reserves two lines at the base size;
        // text that would exceed two lines is shrunk (in 3px steps) down to the
        // floor so it never overflows the box.
        private const float QuestionMaxFontSize = 55f;
        private const float QuestionMinFontSize = 28f;
        private const float QuestionFontStep = 3f;

        // ── UI element cache ───────────────────────────────────────────────────

        private Label tagLabel;
        private VisualElement questionBox;
        private Label questionLabel;
        private Button cancelButton;
        private Label cancelLabel;
        private Button confirmButton;
        private Label confirmLabel;

        // Whether the element queries / click registrations have run. The cached
        // prefab instance keeps stable references, so this is set once.
        private bool elementsQueried;

        // ── Pending open state (applied in OnPopupOpened) ──────────────────────
        // Elements are queried lazily on first open, so the open methods cannot set
        // their text directly; they stash here and OnPopupOpened applies after query.

        private string pendingTag = DefaultTag;
        private string pendingQuestion = string.Empty;
        private string pendingConfirmText = DefaultConfirmText;
        private string pendingCancelText = DefaultCancelText;

        // When true OnPopupOpened hides the cancel button (single-button notice).
        private bool pendingAcknowledgeOnly;

        // Generation token for the question auto-fit loop. Bumped on every open AND
        // close so a scheduled FitQuestionText from a prior/cancelled open becomes
        // stale and bails — preventing duplicate fit loops on rapid re-open and an
        // unbounded per-frame reschedule on a popup that was closed before its
        // layout resolved (a closed popup has width 0, which the loop waits on).
        private int fitToken;

        // ── Public API ─────────────────────────────────────────────────────────

        /// <summary>
        /// Opens the two-button confirm popup and returns a task that resolves to
        /// <c>true</c> when the confirm button is clicked and <c>false</c> when the
        /// cancel button, backdrop, or back/ESC dismisses it (or <c>OperationCanceled</c>
        /// if the popup is re-opened or destroyed while pending — see base contract).
        /// </summary>
        /// <param name="contentText">The question / body line shown to the player.</param>
        /// <param name="confirmText">Confirm button label (defaults to "확인").</param>
        /// <param name="cancelText">Cancel button label (defaults to "취소").</param>
        public UniTask<bool> OpenAsync(
            string contentText, string confirmText, string cancelText)
        {
            pendingTag = DefaultTag;
            pendingQuestion = contentText ?? string.Empty;
            pendingConfirmText =
                string.IsNullOrEmpty(confirmText) ? DefaultConfirmText : confirmText;
            pendingCancelText =
                string.IsNullOrEmpty(cancelText) ? DefaultCancelText : cancelText;
            pendingAcknowledgeOnly = false;

            // OpenPopupAsync creates (and replaces any stale) resultSource, shows the
            // popup, and returns the UniTask<bool> that resolves on close.
            return OpenPopupAsync();
        }

        /// <summary>
        /// Opens the popup as a single-button acknowledge notice (the cancel button
        /// is hidden) and returns a task that resolves when the player dismisses it
        /// (button, backdrop, or back/ESC). Used by the Steam save flow for notices
        /// the player can only acknowledge — e.g. a save refused by a newer client.
        /// The <paramref name="heading"/> is shown in the gold tag slot. The bool
        /// result is meaningless here (no choice) and is ignored by callers.
        /// </summary>
        public UniTask<bool> OpenAcknowledgeAsync(
            string heading, string message, string buttonText = DefaultAcknowledgeText)
        {
            pendingTag = string.IsNullOrEmpty(heading) ? DefaultTag : heading;
            pendingQuestion = message ?? string.Empty;
            pendingConfirmText =
                string.IsNullOrEmpty(buttonText) ? DefaultAcknowledgeText : buttonText;
            pendingCancelText = string.Empty;
            pendingAcknowledgeOnly = true;

            return OpenPopupAsync();
        }

        // ── PopupViewBase overrides ────────────────────────────────────────────

        protected override void OnPopupOpened()
        {
            base.OnPopupOpened();

            if (!elementsQueried)
            {
                tagLabel = root.Q<Label>("confirm-popup__tag");
                questionBox = root.Q<VisualElement>("confirm-popup__question-box");
                questionLabel = root.Q<Label>("confirm-popup__question");
                cancelButton = root.Q<Button>("confirm-popup__cancel");
                cancelLabel = root.Q<Label>("confirm-popup__cancel-label");
                confirmButton = root.Q<Button>("confirm-popup__confirm");
                confirmLabel = root.Q<Label>("confirm-popup__confirm-label");

                cancelButton.clicked += OnCancelClicked;
                confirmButton.clicked += OnConfirmClicked;

                elementsQueried = true;
            }

            tagLabel.text = pendingTag;
            questionLabel.text = pendingQuestion;
            confirmLabel.text = pendingConfirmText;
            cancelLabel.text = pendingCancelText;

            // Reset to the base font, then shrink-to-fit after layout. Reset is
            // required so a previous open's shrunk size never carries over to a
            // shorter message on the cached instance. The token invalidates any fit
            // loop still pending from a prior open.
            questionLabel.style.fontSize = QuestionMaxFontSize;
            int token = ++fitToken;
            questionLabel.schedule.Execute(() => FitQuestionText(token));

            // Acknowledge mode presents one dismiss action; the two-button flow
            // restores the cancel button.
            cancelButton.style.display =
                pendingAcknowledgeOnly ? DisplayStyle.None : DisplayStyle.Flex;
        }

        protected override void OnPopupClosed()
        {
            base.OnPopupClosed();

            // Invalidate any pending question auto-fit so it stops (a closed popup
            // has width 0, which the fit loop would otherwise wait on every frame).
            // The confirm/cancel outcome itself is owned by the base resultSource —
            // nothing else to do here.
            fitToken++;
        }

        /// <summary>
        /// Shrinks the question font (in steps) until the wrapped text fits within
        /// TWO lines, then stops. The text's natural height is obtained with
        /// <see cref="UnityEngine.UIElements.TextElement.MeasureTextSize"/> at the
        /// box width — NOT from <c>resolvedStyle.height</c>, which the fixed-height
        /// box clamps (hiding overflow). The limit is two line-heights at the
        /// current font (both measured at the same font, so the comparison is
        /// self-consistent and stays valid as the font shrinks). Runs after layout
        /// via the scheduler and re-schedules itself a frame at a time — to wait for
        /// the first valid layout (box width &gt; 0) and to re-measure after each
        /// reduction relayouts. Terminates at the font floor or once it fits.
        /// </summary>
        private void FitQuestionText(int token)
        {
            // Stale: the popup was re-opened or closed since this fit was scheduled.
            if (token != fitToken || questionLabel == null || questionBox == null)
            {
                return;
            }

            float boxWidth = questionBox.resolvedStyle.width;
            float currentFont = questionLabel.resolvedStyle.fontSize;
            // Layout not resolved yet (width ~0 / font ~0 before the first pass) —
            // try again next frame. The token guard above stops this retry from
            // spinning forever once the popup is closed (closed → width 0).
            if (boxWidth <= 1f || currentFont <= 0f)
            {
                questionLabel.schedule.Execute(() => FitQuestionText(token));
                return;
            }

            // Single-line height of THIS text (measured unwrapped, width Undefined),
            // and the wrapped height of the same text at the box width. Measuring the
            // actual text — not a Latin sample like "Ay" — gives the correct line
            // height for the message's script (Korean lines are taller than Latin),
            // so a genuine two-line message is not shrunk by a too-tight limit. Both
            // use the same current font, so the limit tracks the font as it shrinks.
            // (Assumes the message has no manual line breaks, which confirm prompts
            // do not.)
            float lineHeight = questionLabel.MeasureTextSize(
                questionLabel.text, 0f, VisualElement.MeasureMode.Undefined,
                0f, VisualElement.MeasureMode.Undefined).y;
            float textHeight = questionLabel.MeasureTextSize(
                questionLabel.text, boxWidth, VisualElement.MeasureMode.Exactly,
                0f, VisualElement.MeasureMode.Undefined).y;

            // Allow up to two lines (+ a small slack for sub-pixel rounding).
            float twoLineLimit = lineHeight * 2f + 1f;

            if (textHeight > twoLineLimit && currentFont > QuestionMinFontSize)
            {
                float next = Mathf.Max(QuestionMinFontSize, currentFont - QuestionFontStep);
                questionLabel.style.fontSize = next;
                questionLabel.schedule.Execute(() => FitQuestionText(token));
            }
        }

        // ── Button handlers ────────────────────────────────────────────────────

        private void OnCancelClicked()
        {
            // The base RequestClose resolves the awaiter to false (cancel/dismiss).
            RequestClose();
        }

        private void OnConfirmClicked()
        {
            // SetResult(true) must run BEFORE RequestClose — RequestClose calls
            // SetResult(false) internally, and the first TrySetResult wins, so
            // setting true here makes the awaiter observe confirm.
            SetResult(true);
            RequestClose();
        }
    }
}
