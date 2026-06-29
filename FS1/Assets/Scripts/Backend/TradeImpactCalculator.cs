using System;

namespace FS1.Backend
{
    // The ONE C# 거래량 즉시 반영(trade impact, phase 4) formula — the byte-identical mirror of the go
    // server's genv/trade_impact.go pure pipeline. A buy raises the (port, goods) 시세, a sell lowers
    // it, proportional to the traded quantity. The localbackend applies it inline at trade commit
    // (LocalBackendTradeEconomy.ApplyImpact drives this math); the go server applies the SAME math
    // inline in route/trade/{buy,sell}.go.
    //
    // NOT #if-gated (it sits beside TradePriceCalculator / TradePricePercentMeanReversion in
    // FS1.Backend): the apply is localbackend-only, but keeping the pure math here lets it be
    // unit-tested without the localbackend gate and keeps the single-formula discipline. It depends
    // on no Unity/CMS/backend types — pure math over caller-supplied tuning params, and reuses
    // TradePricePercentMeanReversion.ComputeStability / ComputeCcuFactor (the 발전도/동접 math both
    // trade-percent subsystems share).
    //
    // The integer bp coefficients (stability, devBp, ccuFactor, impactDevBp) use truncate-toward-zero
    // integer division — bit-identical across Go and C#. The magnitude (coreMag/shape/damp) is double
    // and uses ln() — transcendental, NOT bit-identical across runtimes. That is fine: impact is
    // applied on the AUTHORITY only (go applies its own, localbackend its own — independent worlds;
    // the client never recomputes the delta), so only the formula SHAPE is parity-relevant.
    //
    // Tuning constants: go cvar tradeImpact + tradePricePercent / localbackend LocalTradePricePercentCvar
    // (Impact + shared); the pure functions take them as explicit int params so the two
    // runtimes transcribe identically.
    public static class TradeImpactCalculator
    {
        // The fixed-point pivot S (= ×1.0) for all bp coefficients (10000 == 1.0). Mirror of go impactScale.
        // internal so the event impact-mod (LocalBackendTradeEconomy.ApplyImpact's Glut over-apply) divides
        // its bp multiplier by the SAME named scale instead of a magic literal, matching go where
        // ApplyImpact references the shared `impactScale` const.
        internal const long ImpactScale = 10000;

        // ImpactDevBp is the 발전도 × 동접 stabilization coefficient (bp) the magnitude divides by — a
        // more developed / busier port has a LARGER value and thus a smaller per-trade move. Mirror of
        // go impactDevBp (weight 완화):
        //   devBp       = S + stability*devSpreadBp/1000
        //   raw         = devBp*ccuFactor/S
        //   impactDevBp = S + (raw-S)*devImpactWeightBp/S
        // long truncate-toward-zero throughout (matches go int64 + the HTML idiv = Math.trunc).
        public static int ImpactDevBp(int stability, int ccuFactor, int devSpreadBp, int devImpactWeightBp)
        {
            long devBp = ImpactScale + (long)stability * devSpreadBp / 1000;
            long raw = devBp * ccuFactor / ImpactScale;
            return (int)(ImpactScale + (raw - ImpactScale) * devImpactWeightBp / ImpactScale);
        }

        // CoreMagNotional is the 거래대금(notional) core magnitude in %p (raw, pre-shape, pre-damp) —
        // mirror of go impactCoreMagNotional: count*basePrice*volBp / (coinDepth*impactDevBp). double
        // (NOT rounded) so a sub-1%p move accumulates instead of truncating to 0. Left-associative
        // product then one divide, matching the go expression.
        public static double CoreMagNotional(int count, int basePrice, int impactDevBp, int volBp, int coinDepth)
        {
            if (count <= 0)
            {
                return 0;
            }
            return (double)count * basePrice * volBp / ((double)coinDepth * impactDevBp);
        }

        // ShapeLog applies the 로그(log) 거래량 곡선 — mirror of go impactShapeLog:
        // sc = max(1e-6, shapeScale); shaped = sc*ln(1 + m/sc). Below shapeScale it is ~linear; above
        // it the move grows only logarithmically so one huge trade cannot spike the 시세 proportionally.
        public static double ShapeLog(double coreMag, int shapeScale)
        {
            if (coreMag <= 0)
            {
                return 0;
            }
            double sc = Math.Max(1e-6, shapeScale);
            return sc * Math.Log(1 + coreMag / sc);
        }

        // DampEdge applies the 밴드 가장자리(edge) 위치 감쇠 + room clamp — mirror of go impactDampEdge:
        // room = side>0 ? upper-p : p-lower; if room<=0 no move; under edgeStart the move is scaled by
        // room/edgeStart; the final move is clamped to room so one trade can't overshoot the band edge.
        // p is the 시세 percent at apply time (the gate-read int is precise enough for the room calc).
        public static double DampEdge(double shaped, double p, int side, int lower, int upper, int edgeStart)
        {
            double room = side > 0 ? upper - p : p - lower;
            if (room <= 0)
            {
                return 0;
            }
            double mag = shaped;
            if (room < edgeStart)
            {
                mag = shaped * room / edgeStart;
            }
            if (mag > room)
            {
                mag = room;
            }
            return mag;
        }

        // ClampDouble returns v clamped to [lo, hi] — the band clamp for the double percent accumulator
        // (the localbackend in-process equivalent of the go atomic Lua clamp). Mirror of go clampF64.
        public static double ClampDouble(double v, double lo, double hi)
        {
            if (v < lo)
            {
                return lo;
            }
            if (v > hi)
            {
                return hi;
            }
            return v;
        }
    }
}
