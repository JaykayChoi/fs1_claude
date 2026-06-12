using System;
using FS1.ViewModels.Dialogue;

namespace FS1.Views.Dialogue
{
    /// <summary>
    /// Render port the <c>DialogueService</c> drives. Implemented by
    /// <c>DialogueOverlayView</c> (the persistent-HUD MonoBehaviour).
    ///
    /// It exists so the Service depends only on this narrow rendering contract — never the
    /// concrete View type — which (a) keeps the View→Service direction one-way per
    /// CLIENT_RULE §10.2, and (b) lets the EditMode state-machine test drive the Service
    /// against a trivial fake instead of instantiating a UIDocument MonoBehaviour.
    ///
    /// The View receives <c>onAdvance</c> as a plain <see cref="Action"/>; it never learns
    /// the Service type. The View coalesces same-frame click+key input to ≤1 advance/frame
    /// before raising <c>onAdvance</c>, so the Service stays frame-agnostic.
    /// </summary>
    public interface IDialogueView
    {
        /// <summary>
        /// Reveals the overlay, stores the advance + skip delegates, and renders the first
        /// row. <paramref name="onSkip"/> is invoked by the overlay's skip button to close
        /// the dialogue immediately (which fires the session's onClosed callback).
        /// </summary>
        void Show(Action onAdvance, Action onSkip, DialogueViewModel firstRow);

        /// <summary>Renders a subsequent row over the already-visible overlay.</summary>
        void Render(DialogueViewModel row);

        /// <summary>Hides the overlay and clears the advance delegate.</summary>
        void Hide();
    }
}
