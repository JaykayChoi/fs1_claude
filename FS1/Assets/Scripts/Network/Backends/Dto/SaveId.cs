using System;

namespace FS1.Network.Backends
{
    /// <summary>
    /// Strongly-typed identifier for a save file, wrapping a <see cref="Guid"/>.
    /// Using a dedicated struct (instead of a raw Guid or string) prevents
    /// accidental mixing of save identifiers with other Guid/string values and
    /// documents intent at call sites.
    /// </summary>
    public readonly struct SaveId : IEquatable<SaveId>
    {
        /// <summary>The underlying unique value.</summary>
        public Guid Value { get; }

        /// <summary>Creates a <see cref="SaveId"/> from an existing <see cref="Guid"/>.</summary>
        public SaveId(Guid value)
        {
            Value = value;
        }

        /// <summary>Creates a brand-new random <see cref="SaveId"/>.</summary>
        public static SaveId New()
        {
            return new SaveId(Guid.NewGuid());
        }

        /// <summary>Returns the canonical string form of the identifier.</summary>
        public override string ToString()
        {
            return Value.ToString();
        }

        /// <summary>Parses a <see cref="SaveId"/> from its canonical string form.</summary>
        public static SaveId FromString(string value)
        {
            return new SaveId(Guid.Parse(value));
        }

        public bool Equals(SaveId other)
        {
            return Value.Equals(other.Value);
        }

        public override bool Equals(object obj)
        {
            return obj is SaveId other && Equals(other);
        }

        public override int GetHashCode()
        {
            return Value.GetHashCode();
        }

        public static bool operator ==(SaveId left, SaveId right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(SaveId left, SaveId right)
        {
            return !left.Equals(right);
        }
    }
}
