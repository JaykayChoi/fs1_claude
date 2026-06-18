using System;

namespace FS1.Models.Application
{
    // Bitmask of which sections the shared ItemQuantityPopupView renders for a given
    // open. Modeled on HudChromeSet: stable power-of-two bits, a composite All, and a
    // per-flag toggle contract — the popup turns each section root's .hidden class on/off
    // by (Sections & flag) != 0, exactly as HudChromeView toggles its chrome regions.
    //
    // The same VM-less callback popup serves two callers with different needs:
    //   - Market 구매 opens Sections = All (header + quantity + capacity + gold + payment
    //     + buttons): the full buy-quantity modal.
    //   - Storage load/unload opens Quantity | Capacity | Buttons: a quantity stepper with
    //     a target-capacity preview row and the confirm/cancel buttons only (no item header,
    //     no gold balance, no payment total).
    //
    // Section → UXML root mapping (the elements the popup queries + toggles):
    //   Header   → item-quantity-popup__header     (icon + name + trend + per-unit price)
    //   Quantity → item-quantity-popup__qtybox     (stepper + value + slider + preset chips)
    //   Capacity → item-quantity-popup__cap-row    (적재 용량 label + fill bar + value)
    //   Gold     → item-quantity-popup__gold-row   (보유 금화 row)
    //   Payment  → item-quantity-popup__total-row  AND item-quantity-popup__divider
    //              (the divider sits directly above the total row and toggles WITH Payment)
    //   Buttons  → item-quantity-popup__actions    (취소 / confirm action row)
    //
    // Adding a new section means:
    //   1. Add a flag here (next power of two) and OR it into All.
    //   2. Add the element + a name attribute to item-quantity-popup.uxml.
    //   3. Query + toggle it by flag in ItemQuantityPopupView.OnPopupOpened.
    //   4. OR the flag into the callers that should show it.
    // Bit assignment is intentionally stable (not "last value + 1") so a persisted/old
    // value keeps meaning the same sections — the same rationale as HudChromeSet.
    [Flags]
    public enum ItemQuantityPopupSections
    {
        None = 0,

        Header = 1 << 0,
        Quantity = 1 << 1,
        Capacity = 1 << 2,
        Gold = 1 << 3,
        // The 결제 금액 total row AND the hairline divider above it toggle together with
        // this flag (the divider only makes sense when the total row is shown).
        Payment = 1 << 4,
        Buttons = 1 << 5,

        // Full buy-quantity modal (the market case). Storage composes its own subset
        // (Quantity | Capacity | Buttons) rather than using All.
        All = Header | Quantity | Capacity | Gold | Payment | Buttons,
    }
}
