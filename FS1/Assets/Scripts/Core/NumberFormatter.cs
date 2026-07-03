namespace FS1.Core
{
    /// <summary>
    /// Number formatting utility. Two display styles:
    /// <see cref="FormatCompact(long, int)"/> abbreviates large numbers with metric
    /// suffixes (K, M, B, T); <see cref="FormatThousands"/> shows the full value with
    /// thousands separators.
    ///
    /// <code>
    /// NumberFormatter.FormatCompact(12345)        → "12K"
    /// NumberFormatter.FormatCompact(12345, 1)     → "12.3K"
    /// NumberFormatter.FormatCompact(12345, 3)     → "12.345K"
    /// NumberFormatter.FormatCompact(1234567, 2)   → "1.23M"
    /// NumberFormatter.FormatCompact(999)           → "999"
    /// NumberFormatter.FormatCompact(-5400, 1)     → "-5.4K"
    /// NumberFormatter.FormatThousands(1234)        → "1,234"
    /// NumberFormatter.FormatThousands(1000000)     → "1,000,000"
    /// </code>
    /// </summary>
    public static class NumberFormatter
    {
        private static readonly (long Threshold, string Suffix)[] Tiers =
        {
            (1_000_000_000_000L, "T"),
            (1_000_000_000L,     "B"),
            (1_000_000L,         "M"),
            (1_000L,             "K"),
        };

        /// <summary>
        /// Format a number with metric suffix (K/M/B/T).
        /// </summary>
        /// <param name="value">The number to format.</param>
        /// <param name="decimalPlaces">
        /// Number of decimal digits after the abbreviated value.
        /// 0 (default) = truncate to integer: 12345 → "12K".
        /// 1 = one decimal: 12345 → "12.3K".
        /// 3 = three decimals: 12345 → "12.345K".
        /// </param>
        /// <returns>Abbreviated string, or plain number if below 1000.</returns>
        public static string FormatCompact(long value, int decimalPlaces = 0)
        {
            if (value == 0)
            {
                return "0";
            }

            if (value == long.MinValue)
            {
                return FormatCompact((double)value, decimalPlaces);
            }

            bool negative = value < 0;
            long abs = negative ? -value : value;
            string prefix = negative ? "-" : "";

            for (int i = 0; i < Tiers.Length; i++)
            {
                if (abs >= Tiers[i].Threshold)
                {
                    double divided = (double)abs / Tiers[i].Threshold;
                    string formatted = FormatWithDecimals(divided, decimalPlaces);
                    return $"{prefix}{formatted}{Tiers[i].Suffix}";
                }
            }

            return value.ToString();
        }

        /// <summary>
        /// Format a number with thousands separators for full-precision display
        /// (gold / gem / price / count fields). No abbreviation — use
        /// <see cref="FormatCompact(long, int)"/> when horizontal space is tight.
        /// Behaviorally identical to the former inline <c>value.ToString("N0")</c>
        /// call sites this centralizes.
        /// </summary>
        public static string FormatThousands(long value)
        {
            return value.ToString("N0");
        }

        /// <summary>
        /// Double overload for non-integer values.
        /// </summary>
        public static string FormatCompact(double value, int decimalPlaces = 0)
        {
            if (value == 0)
            {
                return "0";
            }

            bool negative = value < 0;
            double abs = negative ? -value : value;
            string prefix = negative ? "-" : "";

            for (int i = 0; i < Tiers.Length; i++)
            {
                if (abs >= Tiers[i].Threshold)
                {
                    double divided = abs / Tiers[i].Threshold;
                    string formatted = FormatWithDecimals(divided, decimalPlaces);
                    return $"{prefix}{formatted}{Tiers[i].Suffix}";
                }
            }

            return FormatWithDecimals(abs, decimalPlaces);
        }

        // Truncate (not round) to the specified decimal places.
        // 12.9999 with 1 decimal → "12.9", not "13.0".
        // This matches game UI conventions where players expect exact values.
        private static string FormatWithDecimals(double value, int places)
        {
            if (places <= 0)
            {
                return ((long)value).ToString();
            }

            double factor = 1;
            for (int i = 0; i < places; i++)
            {
                factor *= 10;
            }

            double truncated = System.Math.Floor(value * factor) / factor;
            return truncated.ToString($"F{places}");
        }
    }
}
