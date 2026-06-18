using System;
using FS1.Cms;
using FS1.Models.Application;
using UnityEngine;

namespace FS1.Views.Port
{
    // Open-time snapshot driving the shared ItemQuantityPopupView. Economic values do NOT
    // change while the modal is open (the popup is a blocking modal — the player cannot buy
    // elsewhere or move cargo while it is up), so a one-time snapshot taken at Open is
    // equivalent to the old live-per-Render VM reads — market parity (P3/D1).
    //
    // The popup is VM-less: it self-computes the payment total and the confirm gating via the
    // pure methods ON THIS type (TotalFor / CapLeft / IsCapFull / ClampQty / CapFillFraction /
    // CapWouldOverflow / CanConfirm), so the View holds NO business logic (CLIENT_RULE §3) and
    // the gating is unit-testable without a View. The market BuildParams, the storage BeginMove,
    // and the popup Render all share these identical formulas.
    //
    // A sealed class (NOT a readonly struct): the call sites use object-initializer syntax
    // (new ItemQuantityPopupParams { ... }), which needs settable members.
    //
    // Localized button labels are passed as (key, fallback) PAIRS — not resolved strings — so the
    // popup re-resolves them in OnLocaleChanged on a KR↔EN flip, exactly like its own static
    // labels (this gives storage the same live relocalization market already had).
    public sealed class ItemQuantityPopupParams
    {
        // Which sections the popup renders this open (per-flag .hidden toggle — see the enum).
        public ItemQuantityPopupSections Sections { get; set; }

        // Upper bound for the quantity stepper/slider; clamped to at least 1 by ClampQty.
        public int Max { get; set; }

        // ── Header snapshot (only read when the Header flag is set) ──
        public string HeaderName { get; set; }
        public int Percent { get; set; }
        public long UnitPrice { get; set; }
        // Addressables address (NOT a Texture2D) so the popup keeps its async icon-load path.
        public string HeaderIconAddress { get; set; }
        public EItemGrade IconGrade { get; set; }
        public int IconCount { get; set; }

        // ── Capacity snapshot (only read when the Capacity flag is set) ──
        // CapUsed/CapMax describe the TARGET container (market: fleet hold; storage load:
        // ship-hold; storage unload: warehouse). CapMax CAN be 0 (storage unload with no
        // storage facility placed) — every formula below guards CapMax <= 0 so the bar never
        // divides by zero / produces a NaN width.
        public int CapUsed { get; set; }
        public int CapMax { get; set; }

        // ── Payment snapshot (only read when the Payment flag is set) ──
        public long Gold { get; set; }

        // ── Button labels as (key, fallback) so the popup relocalizes on locale change ──
        public string ConfirmKey { get; set; }
        public string ConfirmFallback { get; set; }
        public string CancelKey { get; set; }
        public string CancelFallback { get; set; }

        // Fired with the chosen quantity on confirm. The popup snapshots it locally and closes
        // BEFORE invoking, so the caller may re-open/rebind synchronously. The domain action
        // (market .Forget() buy, storage ExecuteMove) lives entirely in the caller's delegate.
        public Action<int> OnConfirm { get; set; }

        // Cargo room left in the target. Clamped at 0 to match the old MarketBuyPopupViewModel
        // overfill edge (CapUsed > CapMax reads as no room, not negative). CapMax <= 0 → 0.
        public int CapLeft => CapMax > 0 ? Mathf.Max(0, CapMax - CapUsed) : 0;

        // No room for even one unit. CapMax <= 0 → false (the popup does not own the cap gate
        // when no capacity is configured; storage's Max is capacity-clamped upstream anyway).
        public bool IsCapFull => CapMax > 0 && CapLeft < 1;

        // Clamp an arbitrary requested quantity into [1, max(1, Max)].
        public int ClampQty(int qty) => Mathf.Clamp(qty, 1, Mathf.Max(1, Max));

        // Payment for qty units at the snapshot unit price.
        public long TotalFor(int qty) => (long)qty * UnitPrice;

        // Fill fraction (0..1) for the capacity bar. CapMax <= 0 → 0 (never divide by zero).
        public float CapFillFraction(int qty)
            => CapMax > 0 ? Mathf.Clamp01((CapUsed + qty) / (float)CapMax) : 0f;

        // The cap "used+qty / cap" value shows red when the target room is exhausted at qty.
        // CapMax <= 0 → false.
        public bool CapWouldOverflow(int qty) => CapMax > 0 && qty >= CapLeft;

        // Confirm allowed: cargo room (only gated when Capacity is shown) AND affordability
        // (only gated when Payment is shown). Storage shows neither Gold nor Payment, so goldOk
        // is vacuously true; and because storage Max is already capacity-clamped upstream, capOk
        // is also effectively always true there (the disable is structurally unreachable in
        // storage — the cap row is a display-only live preview).
        public bool CanConfirm(int qty)
        {
            bool capOk = (Sections & ItemQuantityPopupSections.Capacity) == 0 || !IsCapFull;
            bool goldOk = (Sections & ItemQuantityPopupSections.Payment) == 0
                || TotalFor(qty) <= Gold;
            return capOk && goldOk;
        }
    }
}
