using System;

namespace FS1.Backend.Dto
{
    /// <summary>
    /// Strongly-typed identifier for a save slot, wrapping the SQLite
    /// <c>users.user_id</c> (INTEGER PRIMARY KEY AUTOINCREMENT) as a <see cref="long"/>.
    /// Using a dedicated struct (instead of a raw long or string) prevents
    /// accidental mixing of save identifiers with other integer values and
    /// documents intent at call sites.
    ///
    /// NAMING NOTE: the type keeps the historical name <c>SaveId</c> even though it
    /// now backs <c>users.user_id</c> (the legacy save-files table was replaced by
    /// `users` in the SQLite users refactor). The name is kept deliberately to bound churn in
    /// <c>ISaveBackend</c> / save-list UI / <c>LocalBackend.ActiveSaveId</c>; a
    /// SaveId→UserId rename pass is a possible follow-up, out of scope here.
    /// See <c>.claude/rules/SQLITE_SCHEMA.md</c>.
    ///
    /// MINTING: there is no <c>New()</c> factory any more — ids are assigned by
    /// SQLite AUTOINCREMENT at INSERT time (<c>last_insert_rowid()</c>), never
    /// minted client-side. Construct one only from a value the DB produced.
    /// </summary>
    public readonly struct SaveId : IEquatable<SaveId>
    {
        /// <summary>The underlying unique value (users.user_id).</summary>
        public long Value { get; }

        /// <summary>Creates a <see cref="SaveId"/> from a DB-assigned user_id.</summary>
        public SaveId(long value)
        {
            Value = value;
        }

        /// <summary>Returns the canonical string form of the identifier.</summary>
        public override string ToString()
        {
            return Value.ToString();
        }

        /// <summary>Parses a <see cref="SaveId"/> from its canonical string form.</summary>
        public static SaveId FromString(string value)
        {
            return new SaveId(long.Parse(value));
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
