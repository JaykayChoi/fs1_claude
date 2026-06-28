using System;

namespace FS1.Core.Base
{
    // Obfuscated numeric value types for the Steam (localbackend) cheat-defense model.
    //
    // Threat: a memory scanner (Cheat Engine etc.) searches RAM for a known plaintext
    // value (a facility position, an item amount) and edits it. These types keep the
    // plaintext out of any single field, so a naive scan cannot locate it. This is
    // casual-cheat DETERRENCE only — a determined attacker with the binary can still
    // recover the value; we raise the bar, not make it unbreakable
    // (see STEAM_BUILD_MODE.md § Cheat-Defense Policy, Layer 2).
    //
    // Each instance stores a per-instance random `key` plus the value XOR-masked with
    // that key, so the plaintext exists only transiently when deobfuscated. Two
    // instances holding the SAME value almost always carry DIFFERENT keys, so equality
    // and hashing MUST run on the deobfuscated value, never on the masked field — that
    // invariant is the whole reason the operators below deobfuscate before comparing.
    //
    // These types are referenced by localbackend models in EVERY build, so the type
    // names must exist unconditionally. Only the IMPLEMENTATION is gated:
    //   #if FS1_INCLUDE_LOCALBACKEND  -> real obfuscation (editor + Steam builds)
    //   #else                         -> a plain pass-through wrapper, zero overhead
    // Both branches expose an identical public surface, so model code compiles the same
    // way in every define state.
    //
    // Conversion contract (used by every row -> model -> DTO mapper):
    //   (SecureInt)plainValue   -- explicit: obfuscate on the way IN
    //   (int)secureValue        -- implicit: deobfuscate on the way OUT
    // C# does NOT chain two user-defined implicit conversions, so a SecureLong feeding a
    // wrapper-typed DTO field (e.g. Cms.I64Id) needs an explicit hop: (I64Id)(long)secure.

#if FS1_INCLUDE_LOCALBACKEND
    // Per-instance key source. Guid-based so there is no shared mutable RNG state to race
    // across threads, and GetHashCode yields a full 32-bit spread (unlike Random.Next,
    // whose result never sets the sign bit, which would weaken the mask).
    //
    // A ~1/2^32 chance of a 0 key (the value would sit unmasked in `masked` for that one
    // instance) is ACCEPTED at the casual-cheat bar — do NOT special-case 0 away, as
    // rejecting it only narrows the key space and adds a branch for no real gain.
    internal static class SecureKey
    {
        internal static int NextInt()
        {
            return Guid.NewGuid().GetHashCode();
        }

        internal static long NextLong()
        {
            long high = (uint)Guid.NewGuid().GetHashCode();
            long low = (uint)Guid.NewGuid().GetHashCode();
            return (high << 32) | low;
        }
    }
#endif


    /// <summary>
    /// Obfuscated <see cref="int"/>. Store with <c>(SecureInt)value</c>, read with
    /// <c>(int)secure</c>. Equality and hashing are by deobfuscated value.
    /// </summary>
    public readonly struct SecureInt : IEquatable<SecureInt>
    {
#if FS1_INCLUDE_LOCALBACKEND
        private readonly int key;
        private readonly int masked;

        private SecureInt(int key, int masked)
        {
            this.key = key;
            this.masked = masked;
        }

        // XOR is lossless for every bit pattern, so int.MinValue/MaxValue round-trip
        // exactly. default(SecureInt) has key == masked == 0, deobfuscating to 0.
        private int Plain => masked ^ key;

        public static explicit operator SecureInt(int value)
        {
            int key = SecureKey.NextInt();
            return new SecureInt(key, value ^ key);
        }

        public static implicit operator int(SecureInt secure) => secure.Plain;

        public static bool operator ==(SecureInt left, SecureInt right)
        {
            return left.Plain == right.Plain;
        }

        public static bool operator !=(SecureInt left, SecureInt right)
        {
            return left.Plain != right.Plain;
        }

        public bool Equals(SecureInt other) => Plain == other.Plain;

        public override bool Equals(object obj) => obj is SecureInt other && Plain == other.Plain;

        public override int GetHashCode() => Plain.GetHashCode();
#else
        private readonly int value;

        private SecureInt(int value)
        {
            this.value = value;
        }

        public static explicit operator SecureInt(int value) => new SecureInt(value);

        public static implicit operator int(SecureInt secure) => secure.value;

        public static bool operator ==(SecureInt left, SecureInt right)
        {
            return left.value == right.value;
        }

        public static bool operator !=(SecureInt left, SecureInt right)
        {
            return left.value != right.value;
        }

        public bool Equals(SecureInt other) => value == other.value;

        public override bool Equals(object obj) => obj is SecureInt other && value == other.value;

        public override int GetHashCode() => value.GetHashCode();
#endif
    }


    /// <summary>
    /// Obfuscated <see cref="long"/>. Store with <c>(SecureLong)value</c>, read with
    /// <c>(long)secure</c>. Equality and hashing are by deobfuscated value.
    /// </summary>
    public readonly struct SecureLong : IEquatable<SecureLong>
    {
#if FS1_INCLUDE_LOCALBACKEND
        private readonly long key;
        private readonly long masked;

        private SecureLong(long key, long masked)
        {
            this.key = key;
            this.masked = masked;
        }

        // XOR is lossless, so long.MinValue/MaxValue round-trip exactly.
        private long Plain => masked ^ key;

        public static explicit operator SecureLong(long value)
        {
            long key = SecureKey.NextLong();
            return new SecureLong(key, value ^ key);
        }

        public static implicit operator long(SecureLong secure) => secure.Plain;

        public static bool operator ==(SecureLong left, SecureLong right)
        {
            return left.Plain == right.Plain;
        }

        public static bool operator !=(SecureLong left, SecureLong right)
        {
            return left.Plain != right.Plain;
        }

        public bool Equals(SecureLong other) => Plain == other.Plain;

        public override bool Equals(object obj) => obj is SecureLong other && Plain == other.Plain;

        public override int GetHashCode() => Plain.GetHashCode();
#else
        private readonly long value;

        private SecureLong(long value)
        {
            this.value = value;
        }

        public static explicit operator SecureLong(long value) => new SecureLong(value);

        public static implicit operator long(SecureLong secure) => secure.value;

        public static bool operator ==(SecureLong left, SecureLong right)
        {
            return left.value == right.value;
        }

        public static bool operator !=(SecureLong left, SecureLong right)
        {
            return left.value != right.value;
        }

        public bool Equals(SecureLong other) => value == other.value;

        public override bool Equals(object obj) => obj is SecureLong other && value == other.value;

        public override int GetHashCode() => value.GetHashCode();
#endif
    }


    /// <summary>
    /// Obfuscated <see cref="float"/>. Store with <c>(SecureFloat)value</c>, read with
    /// <c>(float)secure</c>. The float's BIT PATTERN is masked (not the value), so NaN
    /// and precision survive the round-trip. The <c>==</c>/<c>!=</c> operators follow
    /// IEEE (NaN != NaN); <c>Equals</c>/<c>GetHashCode</c> follow <see cref="float"/>
    /// semantics (NaN equals NaN, -0 == +0) so the type stays dictionary-safe.
    /// </summary>
    public readonly struct SecureFloat : IEquatable<SecureFloat>
    {
#if FS1_INCLUDE_LOCALBACKEND
        private readonly int key;
        private readonly int maskedBits;

        private SecureFloat(int key, int maskedBits)
        {
            this.key = key;
            this.maskedBits = maskedBits;
        }

        // Mask the reinterpreted int bits, never the float value: XOR-ing a float's
        // numeric value would corrupt NaN/precision, whereas the bit pattern round-trips
        // losslessly. default(SecureFloat) -> bits 0 -> +0.0f.
        private float Plain => BitConverter.Int32BitsToSingle(maskedBits ^ key);

        public static explicit operator SecureFloat(float value)
        {
            int bits = BitConverter.SingleToInt32Bits(value);
            int key = SecureKey.NextInt();
            return new SecureFloat(key, bits ^ key);
        }

        public static implicit operator float(SecureFloat secure) => secure.Plain;

        public static bool operator ==(SecureFloat left, SecureFloat right)
        {
            return left.Plain == right.Plain;
        }

        public static bool operator !=(SecureFloat left, SecureFloat right)
        {
            return left.Plain != right.Plain;
        }

        public bool Equals(SecureFloat other) => Plain.Equals(other.Plain);

        public override bool Equals(object obj) => obj is SecureFloat other && Plain.Equals(other.Plain);

        public override int GetHashCode() => Plain.GetHashCode();
#else
        private readonly float value;

        private SecureFloat(float value)
        {
            this.value = value;
        }

        public static explicit operator SecureFloat(float value) => new SecureFloat(value);

        public static implicit operator float(SecureFloat secure) => secure.value;

        public static bool operator ==(SecureFloat left, SecureFloat right)
        {
            return left.value == right.value;
        }

        public static bool operator !=(SecureFloat left, SecureFloat right)
        {
            return left.value != right.value;
        }

        public bool Equals(SecureFloat other) => value.Equals(other.value);

        public override bool Equals(object obj) => obj is SecureFloat other && value.Equals(other.value);

        public override int GetHashCode() => value.GetHashCode();
#endif
    }


    /// <summary>
    /// Obfuscated <see cref="double"/>. Store with <c>(SecureDouble)value</c>, read with
    /// <c>(double)secure</c>. Like <see cref="SecureFloat"/> it masks the BIT PATTERN (not the
    /// numeric value), so NaN and full double precision survive the round-trip. The
    /// <c>==</c>/<c>!=</c> operators follow IEEE (NaN != NaN); <c>Equals</c>/<c>GetHashCode</c>
    /// follow <see cref="double"/> semantics so the type stays dictionary-safe. Used for the
    /// trade 시세 percent, which accumulates fractional mean-reversion / trade-impact moves and
    /// must keep full precision (the go twin stores float64).
    /// </summary>
    public readonly struct SecureDouble : IEquatable<SecureDouble>
    {
#if FS1_INCLUDE_LOCALBACKEND
        private readonly long key;
        private readonly long maskedBits;

        private SecureDouble(long key, long maskedBits)
        {
            this.key = key;
            this.maskedBits = maskedBits;
        }

        // Mask the reinterpreted long bits, never the double value: XOR-ing a double's numeric
        // value would corrupt NaN/precision, whereas the bit pattern round-trips losslessly.
        // default(SecureDouble) -> bits 0 -> +0.0.
        private double Plain => BitConverter.Int64BitsToDouble(maskedBits ^ key);

        public static explicit operator SecureDouble(double value)
        {
            long bits = BitConverter.DoubleToInt64Bits(value);
            long key = SecureKey.NextLong();
            return new SecureDouble(key, bits ^ key);
        }

        public static implicit operator double(SecureDouble secure) => secure.Plain;

        public static bool operator ==(SecureDouble left, SecureDouble right)
        {
            return left.Plain == right.Plain;
        }

        public static bool operator !=(SecureDouble left, SecureDouble right)
        {
            return left.Plain != right.Plain;
        }

        public bool Equals(SecureDouble other) => Plain.Equals(other.Plain);

        public override bool Equals(object obj) => obj is SecureDouble other && Plain.Equals(other.Plain);

        public override int GetHashCode() => Plain.GetHashCode();
#else
        private readonly double value;

        private SecureDouble(double value)
        {
            this.value = value;
        }

        public static explicit operator SecureDouble(double value) => new SecureDouble(value);

        public static implicit operator double(SecureDouble secure) => secure.value;

        public static bool operator ==(SecureDouble left, SecureDouble right)
        {
            return left.value == right.value;
        }

        public static bool operator !=(SecureDouble left, SecureDouble right)
        {
            return left.value != right.value;
        }

        public bool Equals(SecureDouble other) => value.Equals(other.value);

        public override bool Equals(object obj) => obj is SecureDouble other && value.Equals(other.value);

        public override int GetHashCode() => value.GetHashCode();
#endif
    }
}
