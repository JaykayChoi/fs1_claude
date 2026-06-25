#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // The single localbackend source of the cargo weighted-average COST blend — the bit-for-bit
    // mirror of the go server's two compute sites that MUST agree:
    //   - genv.MergeCargo (fleet.go): blending a load into a destination cargo slot.
    //   - witem.finalizeItemActionInc (item.go:633-659): blending an unload grant into the
    //     destination itemstore stack.
    // Both use the IDENTICAL formula, so load (mergeCargo into the cargo slot) and unload
    // (blend into the itemstore stack) share THIS one helper, exactly as the server keeps the
    // arithmetic identical across the two sites.
    //
    // Formula (int64 intermediates, TRUNCATING integer division):
    //   blended = (oldAmount*oldCost + addAmount*incomingCost) / (oldAmount + addAmount)
    // with two server-faithful guards applied FIRST:
    //   - cost-0 short-circuit: oldCost == 0 && incomingCost == 0 → 0 (a blend of two
    //     cost-0 stacks is 0; skips the arithmetic, matching the server's normal-grant case).
    //   - div-by-zero guard: oldAmount + addAmount == 0 → 0 (a degenerate 0-amount blend).
    // The result is truncated to int (the average_cost column / AverageCost field are int) —
    // the server's int32(blended), so a value that fits int32 round-trips identically.
    //
    // Pure static math (no models, no SQLite, no logging) so the editor test runner can
    // unit-test the boundary/guard cases directly — the LocalStorageGuard pattern.
    //
    // SERVER-PARITY: go/lobbyd/world/witem/item.go#ApplyToInventory — change both sides
    // (file-header granularity: mirrors the weighted-average blend region in
    // finalizeItemActionInc/ApplyToInventory, not a 1:1 func).
    public static class CargoCostBlend
    {
        // Blends an incoming stack (addAmount units at incomingCost) into an existing stack
        // (oldAmount units at oldCost), returning the new weighted-average cost. See the class
        // doc for the formula + the cost-0 / div-by-zero guards (applied in that order).
        public static int Blend(long oldAmount, int oldCost, long addAmount, int incomingCost)
        {
            // cost-0 short-circuit (the server's `oldCost == 0 && incomingCost == 0` case):
            // blending two cost-0 stacks is 0 — skip the arithmetic entirely.
            if (oldCost == 0 && incomingCost == 0)
            {
                return 0;
            }

            // div-by-zero guard (a degenerate 0-amount blend onto an empty stack).
            long total = oldAmount + addAmount;
            if (total == 0)
            {
                return 0;
            }

            // int64 intermediates, truncating division — bit-identical to the server's
            // MergeCargo / finalizeItemActionInc blend.
            long blended = (oldAmount * (long)oldCost + addAmount * (long)incomingCost) / total;
            return (int)blended;
        }
    }
}
#endif
