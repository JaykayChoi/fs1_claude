using System;

namespace FS1.Network.Core
{
    /// <summary>
    /// Server-time-synchronized clock for the FS1 client.
    /// </summary>
    /// <remarks>
    /// Business logic that compares the client "now" against server-issued
    /// timestamps (e.g. <c>MoveStartUnixSec</c>) must read time through this clock
    /// so the comparison is anchored to the server's clock, not the local
    /// device clock.
    ///
    /// Update sources (both invoked by <c>LobbyClient</c>):
    ///   - Login response: seeds the initial diff at session start.
    ///   - Every Pong: refreshes the diff so long-running sessions stay
    ///     resilient to local clock drift.
    ///
    /// No RTT compensation or smoothing is applied. The FS1 protocol uses
    /// second-level precision (the <c>_unix_sec</c> suffix is "unix seconds" in
    /// this project — see GO_RULE.md), so typical network latency is
    /// absorbed by quantization to whole seconds.
    ///
    /// Contract notes for callers:
    ///   - <b>Not thread-safe.</b> All reads and writes must occur on the
    ///     Unity main thread. <c>diffSec</c>/<c>initialized</c> are plain
    ///     fields and concurrent access can tear on 32-bit IL2CPP.
    ///   - <b>Not monotonic.</b> Each <c>UpdateFromServerSec</c> overwrites
    ///     the diff with newest-write-wins semantics; if the server clock
    ///     steps backward (NTP correction, container restart, leap second),
    ///     two consecutive <c>GetUnixSec()</c> reads may report a backward
    ///     jump. Callers that require monotonicity must clamp themselves.
    ///   - <b>Re-login race.</b> A stray Pong response that arrives just
    ///     after a fresh Login can overwrite the freshly-seeded diff. The
    ///     impact is bounded by network jitter (typically &lt; 1s) and the
    ///     next Pong corrects it, so this is accepted by design.
    /// </remarks>
    public interface IGameClock
    {
        /// <summary>True once at least one server response has set the diff.</summary>
        bool IsInitialized { get; }

        /// <summary>
        /// Current server-aligned Unix seconds. If <see cref="IsInitialized"/>
        /// is false, returns the local Unix seconds (diff = 0). Future
        /// callers that run before Login should consult IsInitialized.
        /// </summary>
        long GetUnixSec();

        /// <summary>
        /// Current server-aligned moment as a <see cref="DateTimeOffset"/>,
        /// derived from <see cref="GetUnixSec"/>.
        /// </summary>
        DateTimeOffset GetDateTimeOffset();

        /// <summary>
        /// Server-aligned Unix time as a <b>sub-second</b> double
        /// (<c>UtcNow_ms/1000 + diffSec</c>). Use this — not <see cref="GetUnixSec"/>'s
        /// whole-second value — to drive smooth time-based animation against a
        /// server-issued arrival timestamp: <c>UtcNow</c> is the OS wall clock, so it
        /// survives app background/suspend and reflects real elapsed time on resume.
        /// </summary>
        /// <remarks>
        /// Deliberate tradeoff — server-alignment over local smoothness. <c>diffSec</c>
        /// is whole-second and <b>non-monotonic</b> (overwritten on every Pong, see the
        /// type remarks), so a Pong arriving mid-animation can step the returned value by
        /// up to ±1s — a bounded position "pop" callers must clamp. Do NOT "fix" this by
        /// reverting to a frame-accumulated local timer: that reintroduces the
        /// background/pause incorrectness this method exists to avoid.
        /// </remarks>
        double GetUnixSecondsPrecise();

        /// <summary>
        /// Recompute the diff from a fresh server timestamp. Called by
        /// <c>LobbyClient</c> on Login response and on every Pong.
        /// </summary>
        void UpdateFromServerSec(long serverSec);
    }

    public sealed class GameClock : IGameClock
    {
        // serverSec - localSec at the moment of the last server response.
        // Defaults to 0 so pre-init callers fall back to local time.
        private long diffSec;
        private bool initialized;

        public bool IsInitialized => initialized;

        public long GetUnixSec()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds() + diffSec;
        }

        public DateTimeOffset GetDateTimeOffset()
        {
            return DateTimeOffset.FromUnixTimeSeconds(GetUnixSec());
        }

        public double GetUnixSecondsPrecise()
        {
            // Millisecond-resolution wall clock + whole-second server diff. UtcNow
            // is the OS clock, so backgrounding/suspend advances it by real elapsed
            // time; diffSec keeps it aligned with server-issued timestamps.
            return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0 + diffSec;
        }

        public void UpdateFromServerSec(long serverSec)
        {
            long localSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            diffSec = serverSec - localSec;
            initialized = true;
        }
    }
}
