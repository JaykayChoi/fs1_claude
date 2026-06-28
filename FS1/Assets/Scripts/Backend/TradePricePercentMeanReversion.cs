using System;

namespace FS1.Backend
{
    // The ONE C# 시세 mean reversion formula — the byte-identical mirror of the go server's
    // realmd/schedule/price_percent_mean_reversion.go (the LOCKED phase-2 mean-reverting recovery toward 100). The localbackend
    // wall-clock catch-up (LocalTradePricePercentCatchup) drives this math; the go server drives the SAME
    // math from its realmd hourly cron. Both runtimes compute identical values GIVEN identical inputs
    // + RNG draws — but the RNG draws DIFFER across runtimes (independent worlds, independent seeds),
    // so only the formula SHAPE is parity-tested, never the produced values.
    //
    // NOT #if-gated (it sits beside TradePriceCalculator in FS1.Backend): the catch-up is localbackend-
    // only, but keeping the pure math here lets it be unit-tested without the localbackend gate and
    // keeps the single-formula discipline TradePriceCalculator established. It depends on no
    // Unity/CMS/backend types — pure integer math over caller-supplied tuning params.
    //
    // The 시세 percent ACCUMULATES as a double (NOT rounded) — the stored value keeps its fractional
    // part so sub-1%p moves never truncate away (the same float storage phase-4 trade impact shares).
    // Only the percent + its per-tick step/noise are double; the tuning COEFFICIENTS (stability,
    // pBonus, asym, mult, ccuFactor) stay int bp. IEEE-754 double +−×/ are identical across Go and C#,
    // so this is a DIRECT transcription of price_percent_mean_reversion.go (go float64 ↔ C# double); the
    // wire/price path stays integer (LocalTradePricePercentModel.GetPercent rounds the stored double).
    //
    // Tuning constants come from cvar cvar.Var().TradePricePercent (go) / LocalTradePricePercentCvar (localbackend);
    // the pure functions below take them as explicit int params so the core has zero config
    // dependency and the two runtimes transcribe identically.
    public static class TradePricePercentMeanReversion
    {
        // ComputeStability maps a port's commerce level (C, 1..10) and Port.TradePower (T, 1..100) to
        // a 0..1000 stability score: higher = recovers toward 100 faster. linear = weighted average of
        // the two normalized axes; synergy = their product (rewards ports strong on BOTH); stability =
        // weighted blend of linear + synergy. Mirror of go schedule.ComputeStability.
        public static int ComputeStability(
            int commerceLevel, int tradePower,
            int commerceWeight, int tradePowerWeight, int synLinWeight, int synSynWeight)
        {
            int cNorm = Clamp((commerceLevel - 1) * 1000 / 9, 0, 1000); // C in [1,10] -> [0,1000]
            int tNorm = Clamp((tradePower - 1) * 1000 / 99, 0, 1000);   // T in [1,100] -> [0,1000]

            int linWeightSum = commerceWeight + tradePowerWeight;
            if (linWeightSum == 0)
            {
                linWeightSum = 1; // defensive: a 0/0 cvar must not divide-by-zero
            }
            int linear = (commerceWeight * cNorm + tradePowerWeight * tNorm) / linWeightSum;

            int synergy = cNorm * tNorm / 1000;

            int synWeightSum = synLinWeight + synSynWeight;
            if (synWeightSum == 0)
            {
                synWeightSum = 1;
            }
            return (synLinWeight * linear + synSynWeight * synergy) / synWeightSum;
        }

        // ComputeCcuFactor maps the server's current CCU to a basis-point multiplier on the recovery
        // push: 10000 (×1.0) at ccuBase, sloped by ccuSlopeBp per unit of relative CCU deviation,
        // clamped to [ccuMinFactorBp, ccuMaxFactorBp]. The localbackend is single-player so it passes
        // CCU == ccuBase ⇒ exactly 10000 (×1.0). Mirror of go schedule.ComputeCcuFactor.
        public static int ComputeCcuFactor(
            int ccu, int ccuBase, int ccuSlopeBp, int ccuMinFactorBp, int ccuMaxFactorBp)
        {
            long @base = ccuBase;
            if (@base == 0)
            {
                @base = 1; // defensive divide-by-zero guard (cvar misconfig)
            }
            // long intermediate: (ccu-ccuBase)*ccuSlopeBp overflows int at a per-server CCU of
            // ~215k (with ccuSlopeBp 10000). Dead on localbackend (always ccu == ccuBase), but
            // kept identical to the go int64 widen for faithful transcription.
            long factor = 10000L + (long)(ccu - ccuBase) * ccuSlopeBp / @base;
            if (factor < ccuMinFactorBp)
            {
                return ccuMinFactorBp;
            }
            if (factor > ccuMaxFactorBp)
            {
                return ccuMaxFactorBp;
            }
            return (int)factor;
        }

        // ComputePBonus is the toward-100 probability bonus in percentage POINTS: (stability scaled by
        // probPortBonus) then scaled by the CCU factor. Added to the base probability in AdvanceTick.
        // Mirror of go schedule.ComputePBonus.
        public static int ComputePBonus(int stability, int probPortBonus, int ccuFactor)
        {
            return (stability * probPortBonus / 1000) * ccuFactor / 10000;
        }

        // ComputeAsym is the step-size asymmetry in basis points: how much bigger a toward-100 step is
        // (and smaller an away step) than the neutral step. Scaled by stability and the CCU factor,
        // clamped to probAsymCapBp so an away step's (10000 - asym) multiplier can never go negative.
        // Mirror of go schedule.ComputeAsym.
        public static int ComputeAsym(int stability, int probStepAsym, int ccuFactor, int probAsymCapBp)
        {
            return Clamp((stability * probStepAsym / 1000) * ccuFactor / 10000, 0, probAsymCapBp);
        }

        // AdvanceTick advances one (port, goods) 시세 percent by ONE hourly mean-reversion tick and returns the
        // new percent clamped to the per-goods band [lower, upper]. Mirror of go schedule.AdvanceTick.
        //
        //   - At the pivot (delta == 0): a small symmetric noise nudge, ± random(0, timeRatio).
        //   - Off the pivot: pick a direction with probability pToward biased toward 100
        //     (base + |delta|/probDistDiv + pBonus, clamped [50, probPCap]); the toward step is scaled
        //     up by asym and the away step down by asym, so over many ticks the percent mean-reverts
        //     to 100 at a rate set by stability×CCU.
        //
        // RNG CALL ORDER is part of the contract (tests script a fake to assert exact toward/away/step):
        //   - delta == 0 branch: Sign() then UpTo(timeRatio)
        //   - delta != 0 branch: Pct() then UpTo(timeRatio)
        public static double AdvanceTick(
            double percent, int lower, int upper, int pBonus, int asym,
            int timeRatio, int probBase, int probDistDiv, int probPCap, IMeanReversionRng rng)
        {
            double delta = percent - 100;

            if (delta == 0)
            {
                percent += (double)rng.Sign() * rng.UpTo(timeRatio);
                return ClampDouble(percent, lower, upper);
            }

            double absDelta = delta;
            if (absDelta < 0)
            {
                absDelta = -absDelta;
            }

            // pToward stays an integer whole-percent probability (compared to rng.Pct() 0..99); the
            // percent's fractional part is truncated only for this probability lookup, NOT for the
            // stored value, which keeps its fraction. Mirror of go AdvanceTick's int32(absDelta).
            int pToward = Clamp(probBase + (int)absDelta / probDistDiv + pBonus, 50, probPCap);
            bool toward = rng.Pct() < pToward;

            double sgnDelta = delta < 0 ? -1.0 : 1.0;
            int mult;
            double dir;
            if (toward)
            {
                mult = 10000 + asym;
                dir = -sgnDelta; // toward 100 = opposite the current deviation
            }
            else
            {
                mult = 10000 - asym;
                dir = sgnDelta; // away from 100 = same as the current deviation
            }
            // step keeps its fraction (double division, not int truncation) so a sub-1%p move
            // accumulates into the double percent instead of rounding to 0.
            double step = (double)rng.UpTo(timeRatio) * mult / 10000;

            percent += dir * step;
            return ClampDouble(percent, lower, upper);
        }

        // Clamp returns v clamped to [lo, hi]. Mirror of go schedule.clampI32.
        public static int Clamp(int v, int lo, int hi)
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

        // ClampDouble returns v clamped to [lo, hi] — the band clamp for the double percent
        // accumulator (lo/hi are the per-goods int band, widened to double). Mirror of go clampF64.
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

        // Sign returns -1, 0, or +1 for the sign of v. Mirror of go schedule.signI32.
        public static int Sign(int v)
        {
            if (v > 0)
            {
                return 1;
            }
            if (v < 0)
            {
                return -1;
            }
            return 0;
        }
    }

    // IMeanReversionRng supplies the three random primitives the mean reversion needs. The call ORDER is part of the
    // contract (see AdvanceTick) — tests script a fake to assert the exact toward/away/step branches.
    // Mirror of go schedule.IRng. NOT #if-gated (TradePricePercentMeanReversion references it in every build).
    public interface IMeanReversionRng
    {
        // Sign returns -1 or +1 with equal probability.
        int Sign();

        // UpTo returns a uniform integer in [0, n] INCLUSIVE; n <= 0 yields 0.
        int UpTo(int n);

        // Pct returns a uniform integer in [0, 100).
        int Pct();
    }

    // The production IMeanReversionRng — a System.Random source seeded per construction. The 시세 mean reversion does NOT
    // need crypto-grade randomness (it only nudges a mean-reverting percent), so a fast PRNG is
    // correct. Mirror of go schedule.fRng (NewRng). Tests inject a scripted fake instead; the
    // produced VALUES differ from go's by design (independent runtimes) — only the formula SHAPE is
    // parity-tested. NOT thread-safe; the localbackend catch-up uses it single-threaded under a lock.
    public sealed class MeanReversionRng : IMeanReversionRng
    {
        private readonly Random rng;

        // Builds a seeded production mean-reversion RNG. A run is reproducible from its seed (the catch-up seeds
        // it from wall-clock so the produced sequence is non-repeating across logins).
        public MeanReversionRng(int seed)
        {
            rng = new Random(seed);
        }

        // -1 or +1 with equal probability.
        public int Sign()
        {
            return rng.Next(0, 2) == 0 ? -1 : 1;
        }

        // Uniform integer in [0, n] INCLUSIVE; n <= 0 yields 0. Random.Next(0, n + 1) is [0, n].
        public int UpTo(int n)
        {
            if (n <= 0)
            {
                return 0;
            }
            return rng.Next(0, n + 1);
        }

        // Uniform integer in [0, 100).
        public int Pct()
        {
            return rng.Next(0, 100);
        }
    }
}
