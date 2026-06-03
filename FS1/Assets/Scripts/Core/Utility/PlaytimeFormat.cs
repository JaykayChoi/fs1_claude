using System;
using System.Text;

namespace FS1.Core.Utility
{
    /// <summary>Unit-label style for a formatted duration.</summary>
    public enum DurationUnitStyle
    {
        /// <summary>Single-letter abbreviations: <c>d</c> / <c>h</c> / <c>m</c>.</summary>
        Abbreviated,

        /// <summary>Korean units: <c>일</c> / <c>시간</c> / <c>분</c>.</summary>
        Korean,
    }

    /// <summary>
    /// Options controlling how <see cref="PlaytimeFormat.Format"/> renders a duration.
    /// A plain reference type with property initializers, so <c>new PlaytimeFormatOptions()</c>
    /// yields the sensible compact defaults and <c>new PlaytimeFormatOptions { MaxUnits = 3 }</c>
    /// overrides just one field. Pass one of the <see cref="PlaytimeFormat"/> presets (shared,
    /// no per-call allocation) for the common cases.
    /// </summary>
    public sealed class PlaytimeFormatOptions
    {
        /// <summary>Unit-label style (default <see cref="DurationUnitStyle.Abbreviated"/>).</summary>
        public DurationUnitStyle Style { get; init; } = DurationUnitStyle.Abbreviated;

        /// <summary>
        /// How many of the most-significant units to display, clamped to 1-3. <c>2</c> = compact
        /// (<c>"3d 18h"</c>); <c>3</c> = full (<c>"3d 18h 05m"</c>); <c>1</c> = single biggest unit
        /// (<c>"3d"</c>). Units below the displayed window are dropped (their value is not rounded
        /// into the last shown unit — playtime is a coarse stat, not a precise timer).
        /// </summary>
        public int MaxUnits { get; init; } = 2;

        /// <summary>
        /// Zero-pad each unit AFTER the leading one to two digits (<c>"3h 05m"</c>). The leading
        /// unit is never padded. Default <c>true</c>.
        /// </summary>
        public bool PadLowerUnits { get; init; } = true;

        /// <summary>
        /// Drop trailing zero-valued units from the tail (<c>"50d 00h"</c> → <c>"50d"</c>,
        /// <c>"3h 00m"</c> → <c>"3h"</c>). The leading unit is always kept. Default <c>false</c>.
        /// </summary>
        public bool DropTrailingZeroUnits { get; init; }
    }

    /// <summary>
    /// Shared utility that formats a total duration (in seconds) as a human-readable
    /// day/hour/minute string. Used by the save-list playtime label, but intentionally
    /// general-purpose: any "elapsed / total time" display can reuse it via the options or
    /// presets. Seconds are the smallest unit it renders (sub-minute time shows as <c>"0m"</c>).
    /// </summary>
    public static class PlaytimeFormat
    {
        private const long SecondsPerMinute = 60L;
        private const long SecondsPerHour = 3600L;
        private const long SecondsPerDay = 86400L;

        // Index into the day/hour/minute unit triple (most-significant first).
        private const int UnitCount = 3;

        /// <summary>
        /// Compact preset — abbreviated units, two most-significant units, padded, trailing
        /// zeros kept. e.g. <c>"45m"</c>, <c>"3h 05m"</c>, <c>"3d 18h"</c>, <c>"50d 00h"</c>.
        /// This is the default used by the parameterless-options overload.
        /// </summary>
        public static readonly PlaytimeFormatOptions Compact = new PlaytimeFormatOptions();

        /// <summary>
        /// Full preset — abbreviated units, all three units down to minutes, padded.
        /// e.g. <c>"3h 05m"</c>, <c>"1d 02h 00m"</c>, <c>"3d 18h 05m"</c>.
        /// </summary>
        public static readonly PlaytimeFormatOptions Full = new PlaytimeFormatOptions
        {
            MaxUnits = 3,
        };

        /// <summary>
        /// Korean preset — <c>일/시간/분</c> labels, two most-significant units, no padding,
        /// trailing zeros dropped. e.g. <c>"45분"</c>, <c>"3시간 5분"</c>, <c>"3일 18시간"</c>,
        /// <c>"50일"</c>.
        /// </summary>
        public static readonly PlaytimeFormatOptions Korean = new PlaytimeFormatOptions
        {
            Style = DurationUnitStyle.Korean,
            PadLowerUnits = false,
            DropTrailingZeroUnits = true,
        };

        /// <summary>
        /// Formats <paramref name="totalSeconds"/> as a duration string per
        /// <paramref name="options"/> (defaults to <see cref="Compact"/> when null). A negative
        /// input is clamped to zero. Never returns null/empty — the floor is <c>"0m"</c>.
        /// </summary>
        public static string Format(long totalSeconds, PlaytimeFormatOptions options = null)
        {
            options ??= Compact;

            if (totalSeconds < 0L)
            {
                // A clock can't run backwards; clamp so callers never render a "-5m".
                totalSeconds = 0L;
            }

            // Most-significant first: [days, hours, minutes]. stackalloc keeps this heap-free
            // (the method runs per visible row in the virtualized save list).
            Span<long> values = stackalloc long[UnitCount];
            values[0] = totalSeconds / SecondsPerDay;
            values[1] = (totalSeconds % SecondsPerDay) / SecondsPerHour;
            values[2] = (totalSeconds % SecondsPerHour) / SecondsPerMinute;

            // Leading unit = the most-significant non-zero unit. If every unit is zero
            // (under one minute) fall back to minutes so the result is "0m" / "0분".
            int lead = 0;
            while (lead < UnitCount - 1 && values[lead] == 0L)
            {
                lead++;
            }

            // Display window [lead, end), capped by MaxUnits (clamped 1-3) and the unit count.
            int maxUnits = options.MaxUnits;
            if (maxUnits < 1)
            {
                maxUnits = 1;
            }
            else if (maxUnits > UnitCount)
            {
                maxUnits = UnitCount;
            }

            int end = lead + maxUnits;
            if (end > UnitCount)
            {
                end = UnitCount;
            }

            // Optionally trim trailing zero units, but always keep the leading unit.
            if (options.DropTrailingZeroUnits)
            {
                while (end - 1 > lead && values[end - 1] == 0L)
                {
                    end--;
                }
            }

            var sb = new StringBuilder(16);
            for (int i = lead; i < end; i++)
            {
                if (i > lead)
                {
                    sb.Append(' ');
                    if (options.PadLowerUnits && values[i] < 10L)
                    {
                        // Two-digit pad for non-leading units (hours 0-23, minutes 0-59).
                        sb.Append('0');
                    }
                }

                sb.Append(values[i]);
                sb.Append(UnitLabel(i, options.Style));
            }

            return sb.ToString();
        }

        // Label for the unit at the given index (0=day, 1=hour, 2=minute) in the chosen style.
        private static string UnitLabel(int unitIndex, DurationUnitStyle style)
        {
            switch (style)
            {
                case DurationUnitStyle.Korean:
                    return unitIndex == 0 ? "일" : unitIndex == 1 ? "시간" : "분";
                default:
                    return unitIndex == 0 ? "d" : unitIndex == 1 ? "h" : "m";
            }
        }
    }
}
