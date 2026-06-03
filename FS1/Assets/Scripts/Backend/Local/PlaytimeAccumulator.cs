#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Pure, Unity-free accounting for ACTIVE-gameplay playtime — the testable core behind
    // PlaytimeTracker. It turns a stream of (active, realtimeNow) samples into a running
    // count of unflushed active seconds, excluding any time spent inactive.
    //
    // Model: a "segment" is a contiguous run of active samples. While active, each sample
    // adds the (clamped) positive delta since the previous active sample. Going inactive
    // CLOSES the segment, so the next active sample starts a fresh one and the inactive gap
    // is never bridged into the count. The caller drives "active" (gameplay scene + focused +
    // a save loaded); this class only does the arithmetic, which is why it can be unit-tested
    // deterministically with synthetic timestamps.
    //
    // realtimeNow is expected to be Time.realtimeSinceStartupAsDouble (monotonic; unaffected
    // by timeScale or system-clock changes), but the class takes a plain double so tests need
    // no Unity time.
    public sealed class PlaytimeAccumulator
    {
        // A single Update gap larger than this (seconds) is treated as a pause / stall — e.g.
        // an alt-tab with ProjectSettings.runInBackground=0 (the player loop halts, the wall
        // clock keeps advancing, so the resume sample would otherwise see a huge delta), a GC
        // hitch, or a debugger breakpoint. The excess is discarded so a missed focus callback
        // can never inject a large gap as play time. Normal frame deltas are far below this.
        private readonly double maxSampleDeltaSeconds;

        // realtime of the previous ACTIVE sample, or NaN when the current segment is closed
        // (the last sample was inactive). NaN is the "no open segment" sentinel.
        private double lastActiveRealtime = double.NaN;

        // Active seconds counted but not yet persisted. Fractional; PeekWholeSeconds floors it
        // and Consume subtracts the persisted whole seconds, carrying the remainder.
        private double unflushedSeconds;

        public PlaytimeAccumulator(double maxSampleDeltaSeconds)
        {
            this.maxSampleDeltaSeconds = maxSampleDeltaSeconds;
        }

        // Active seconds accumulated since the last Consume (fractional).
        public double UnflushedSeconds => unflushedSeconds;

        // Feeds one sample. When active and a prior active sample exists, the clamped positive
        // delta is added. When inactive, the open segment is closed so no later sample bridges
        // the gap.
        public void Sample(bool active, double realtimeNow)
        {
            if (!active)
            {
                lastActiveRealtime = double.NaN;
                return;
            }

            if (!double.IsNaN(lastActiveRealtime))
            {
                double delta = realtimeNow - lastActiveRealtime;
                if (delta > 0.0)
                {
                    if (delta > maxSampleDeltaSeconds)
                    {
                        delta = maxSampleDeltaSeconds;
                    }
                    unflushedSeconds += delta;
                }
            }

            lastActiveRealtime = realtimeNow;
        }

        // Whole seconds ready to persist (floor of the unflushed total), never negative.
        public long PeekWholeSeconds()
        {
            long whole = (long)unflushedSeconds;
            return whole < 0L ? 0L : whole;
        }

        // Subtracts persisted whole seconds after a successful write, keeping the fractional
        // remainder so sub-second time is not lost across flushes. A non-positive argument is
        // a no-op.
        public void Consume(long wholeSeconds)
        {
            if (wholeSeconds <= 0L)
            {
                return;
            }

            unflushedSeconds -= wholeSeconds;
            if (unflushedSeconds < 0.0)
            {
                unflushedSeconds = 0.0;
            }
        }

        // Drops the unflushed remainder and closes the open segment without persisting. Used
        // when the active save changes so unattributed time cannot leak onto a different save.
        public void Reset()
        {
            lastActiveRealtime = double.NaN;
            unflushedSeconds = 0.0;
        }
    }
}
#endif
