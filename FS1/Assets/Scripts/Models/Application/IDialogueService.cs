using System;

namespace FS1.Models.Application
{
    /// <summary>
    /// Application Service that drives the CMS-driven two-character dialogue overlay.
    /// Owns the advance/close state machine and the modal gameplay-input toggle, so it
    /// lives in the Application layer (CLIENT_RULE §3) — a View may not own gameplay-input
    /// state. Callers (the dev console command, future quest/cutscene triggers) inject this
    /// narrow port and never touch the View directly.
    /// </summary>
    public interface IDialogueService
    {
        /// <summary>
        /// Opens the overlay at <paramref name="startNo"/> and walks CMS Dialogue rows one
        /// at a time until it passes <paramref name="endNo"/> or the next row is absent.
        /// </summary>
        /// <param name="startNo">First Dialogue.No to display.</param>
        /// <param name="endNo">Last Dialogue.No to display (inclusive).</param>
        /// <param name="onClosed">
        /// Invoked <b>exactly once</b> when the overlay closes, across every close path —
        /// including the invalid-open early-out (<paramref name="startNo"/> &gt;
        /// <paramref name="endNo"/> or no row at <paramref name="startNo"/>), which fires
        /// the callback once and displays nothing. May be null.
        /// </param>
        void Open(int startNo, int endNo, Action onClosed);

        /// <summary>
        /// Force-closes the overlay if open, releasing the modal input block and firing the
        /// pending <c>onClosed</c> callback once. A no-op when already closed.
        /// </summary>
        void Close();
    }
}
