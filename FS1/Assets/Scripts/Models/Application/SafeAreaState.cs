using UnityEngine;
using FS1.Core.Base;

namespace FS1.Models.Application
{
    // Single-concern Application State: the current display safe-area insets, in PANEL
    // REFERENCE UNITS (same space as VisualElement.style.left/top/right/bottom). It carries
    // exactly one ReactiveProperty<Vector4> with trivial mutation, so per CLIENT_RULE "State
    // convention slimming" the read-only interface, writable interface, and sealed class all
    // live in this one file.
    //
    // Why this state exists: it is the SINGLE source of truth for safe-area insets, replacing
    // the prior per-document GeometryChangedEvent recompute + per-document lastSafeInsets cache
    // that could diverge between documents (one updated, others stale) and that missed a
    // same-pixel landscape↔landscape notch flip entirely (the panel rect does not change, so no
    // GeometryChangedEvent fires). SafeAreaDriver (the sole writer) polls Screen.safeArea +
    // Screen.orientation every tick and writes here; the consolidated chrome's safe-area frame
    // subscribes and reads. One writer, one value — no divergence possible.
    //
    // Inset packing convention (must match SafeArea.GetInsetsInPanelUnits out-param order):
    //   x = left, y = right, z = top, w = bottom.

    /// <summary>
    /// Read-only face for Views / Scene Binders / the App composition root. The single inset
    /// source every safe-area-aware UI reads instead of recomputing per document.
    /// </summary>
    public interface IReadOnlySafeAreaState
    {
        /// <summary>
        /// Current safe-area insets in panel reference units, packed as
        /// (x:left, y:right, z:top, w:bottom). Raises ValueChanged only on an actual change
        /// (ReactiveProperty diffs by value), so subscribers re-layout only when an inset moves.
        /// </summary>
        IReadOnlyReactiveProperty<Vector4> Insets { get; }
    }

    /// <summary>
    /// Writable face for the single inset producer (SafeAreaDriver). No other type writes here.
    /// </summary>
    public interface ISafeAreaState : IReadOnlySafeAreaState
    {
        void SetInsets(Vector4 insets);
    }

    public sealed class SafeAreaState : ISafeAreaState
    {
        private readonly ReactiveProperty<Vector4> insets = new ReactiveProperty<Vector4>(Vector4.zero);

        public IReadOnlyReactiveProperty<Vector4> Insets => insets;

        public void SetInsets(Vector4 value)
        {
            insets.Value = value;
        }
    }
}
