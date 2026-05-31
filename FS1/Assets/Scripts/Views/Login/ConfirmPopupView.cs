using Cysharp.Threading.Tasks;
using FS1.Core.Popup;
using UnityEngine;
using UnityEngine.UIElements;

namespace FS1.Views.Login
{
    /// <summary>
    /// Reusable two-button confirmation modal. The caller awaits
    /// <see cref="OpenAsync"/> which resolves to <c>true</c> when the user clicks
    /// the confirm button and <c>false</c> when they cancel or dismiss the
    /// backdrop. Title / message / button labels are supplied per-open as plain
    /// strings, so a single cached instance serves every confirm prompt.
    /// </summary>
    /// <remarks>
    /// Shared confirmation dialog — the common name future confirmation prompts
    /// should reuse rather than authoring a bespoke popup per case. The labels are
    /// passed directly to <see cref="OpenAsync"/> as plain strings rather than read
    /// from <c>LocalizedString</c> fields (an earlier empty-binding was the bug
    /// that rendered the card with no text). This login screen is pre-localization,
    /// matching the rest of the Steam login UI.
    ///
    /// Not gated by <c>#if FS1_INCLUDE_LOCALBACKEND</c> because it references only
    /// always-compiled types (UI Toolkit, PopupViewBase). The
    /// <see cref="SaveListView"/> that instantiates it is gated, so this view is
    /// effectively unreachable in Mobile builds even though it compiles in all
    /// configurations.
    /// </remarks>
    [RequireComponent(typeof(UIDocument))]
    public sealed class ConfirmPopupView : PopupViewBase
    {
        // ── UI element cache ───────────────────────────────────────────────────

        private Label titleLabel;
        private Label bodyLabel;
        private Button cancelButton;
        private Button confirmButton;

        // ── Internal state ─────────────────────────────────────────────────────

        // Whether UI element queries and event registrations have run. Reset is
        // NOT needed between re-opens because the references are stable for the
        // lifetime of the cached prefab instance.
        private bool elementsQueried;

        // Pending label text captured by OpenAsync. The UI elements are queried
        // lazily in OnPopupOpened, so OpenAsync cannot set their .text directly
        // (it would NRE on the very first open). Instead it stashes the strings
        // here and OnPopupOpened applies them after the query block.
        private string pendingTitle = string.Empty;
        private string pendingMessage = string.Empty;
        private string pendingConfirmText = "Confirm";
        private string pendingCancelText = "Cancel";

        // When true, OnPopupOpened hides the cancel button so the dialog is a
        // single-button acknowledge (a notice the player can only dismiss — no choice
        // to make). Reset to false by the two-button OpenAsync so a later confirm
        // re-open restores both buttons.
        private bool pendingAcknowledgeOnly;

        // ── Public API ─────────────────────────────────────────────────────────

        /// <summary>
        /// Opens the confirm dialog with the given labels and returns a task that
        /// resolves to <c>true</c> when the user confirms and <c>false</c> when
        /// they cancel or click the backdrop.
        /// </summary>
        /// <param name="title">Heading text shown at the top of the card.</param>
        /// <param name="message">Body / explanation text under the title.</param>
        /// <param name="confirmText">Label for the destructive/confirm button.</param>
        /// <param name="cancelText">Label for the cancel button.</param>
        public UniTask<bool> OpenAsync(
            string title,
            string message,
            string confirmText = "Confirm",
            string cancelText = "Cancel")
        {
            // Stash the labels; OnPopupOpened applies them after the lazy element
            // query so this is safe even on the very first open.
            pendingTitle = title ?? string.Empty;
            pendingMessage = message ?? string.Empty;
            pendingConfirmText = string.IsNullOrEmpty(confirmText)
                ? "Confirm"
                : confirmText;
            pendingCancelText = string.IsNullOrEmpty(cancelText)
                ? "Cancel"
                : cancelText;
            pendingAcknowledgeOnly = false;

            // OpenPopupAsync shows the popup and returns the result task that
            // resolves via SetResult(true) on confirm / SetResult(false) on
            // cancel or backdrop dismiss (handled by PopupViewBase).
            return OpenPopupAsync();
        }

        /// <summary>
        /// Opens the dialog as a single-button acknowledge (the cancel button is
        /// hidden) and returns a task that resolves when the user dismisses it. Used
        /// for notices the player can only acknowledge — e.g. a save refused because
        /// it was written by a newer client or a migration could not complete. The
        /// result bool is meaningless here (no choice) and is ignored by callers.
        /// </summary>
        public UniTask<bool> OpenAcknowledgeAsync(
            string title, string message, string buttonText = "OK")
        {
            pendingTitle = title ?? string.Empty;
            pendingMessage = message ?? string.Empty;
            pendingConfirmText = string.IsNullOrEmpty(buttonText) ? "OK" : buttonText;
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
                titleLabel = root.Q<Label>("confirm-popup__title");
                bodyLabel = root.Q<Label>("confirm-popup__body");
                cancelButton = root.Q<Button>("confirm-popup__cancel");
                confirmButton = root.Q<Button>("confirm-popup__confirm");

                cancelButton.clicked += OnCancelClicked;
                confirmButton.clicked += OnConfirmClicked;

                elementsQueried = true;
            }

            // Apply the labels captured by OpenAsync. Done here (not in OpenAsync)
            // because the elements are queried lazily above on first open.
            titleLabel.text = pendingTitle;
            bodyLabel.text = pendingMessage;
            confirmButton.text = pendingConfirmText;
            cancelButton.text = pendingCancelText;

            // Single-button acknowledge mode hides the cancel button entirely so the
            // notice presents one dismiss action; the two-button OpenAsync restores it.
            cancelButton.style.display =
                pendingAcknowledgeOnly ? DisplayStyle.None : DisplayStyle.Flex;
        }

        // ── Button handlers ────────────────────────────────────────────────────

        private void OnCancelClicked()
        {
            // RequestClose calls SetResult(false) internally, signalling cancel
            // to the awaiting caller.
            RequestClose();
        }

        private void OnConfirmClicked()
        {
            // Signal the awaiting caller that the user confirmed, then close.
            // SetResult must be called BEFORE RequestClose because RequestClose
            // calls SetResult(false) internally; setting true here first wins the
            // TrySetResult race.
            SetResult(true);
            RequestClose();
        }
    }
}
