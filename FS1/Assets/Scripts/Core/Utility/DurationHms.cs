using System.Text;

namespace FS1.Core.Utility
{
    /// <summary>
    /// Shared formatting for short "duration / time-remaining" displays rendered with a
    /// clock glyph — the production-popup recipe time and the ocean port-list element time.
    /// Both surfaces use the same <see cref="ClockIcon"/> and the same <c>{h}h{m}m{s}s</c>
    /// text (via <see cref="Format"/>) so they stay visually identical; route any new
    /// clock-prefixed duration label through here rather than re-deriving the format.
    ///
    /// Distinct from <see cref="PlaytimeFormat"/>, which renders coarse day/hour/minute
    /// playtime (no seconds) and drops/pads units — this one always shows h, m AND s.
    /// </summary>
    public static class DurationHms
    {
        private const int SecondsPerMinute = 60;
        private const int SecondsPerHour = 3600;

        /// <summary>Shared clock glyph shown before a formatted duration.</summary>
        public const string ClockIcon = "⏱";

        /// <summary>
        /// Formats <paramref name="totalSeconds"/> as <c>{h}h{m}m{s}s</c>, omitting any
        /// zero-valued component (e.g. <c>"1h23m45s"</c>, <c>"15m"</c>, <c>"1h1s"</c>). A
        /// non-positive input renders <c>"0s"</c> so the result is never empty.
        /// </summary>
        public static string Format(int totalSeconds)
        {
            if (totalSeconds <= 0)
            {
                return "0s";
            }
            int hours = totalSeconds / SecondsPerHour;
            int minutes = (totalSeconds % SecondsPerHour) / SecondsPerMinute;
            int seconds = totalSeconds % SecondsPerMinute;

            var sb = new StringBuilder(12);
            if (hours > 0)
            {
                sb.Append(hours).Append('h');
            }
            if (minutes > 0)
            {
                sb.Append(minutes).Append('m');
            }
            if (seconds > 0)
            {
                sb.Append(seconds).Append('s');
            }
            return sb.ToString();
        }
    }
}
