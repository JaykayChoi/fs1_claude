namespace FS1.Network.Backends
{
    /// <summary>
    /// Metadata describing a single save file (no save blob payload).
    /// </summary>
    /// <remarks>
    /// Init-only nominal record so callers build it with an object initializer
    /// and it stays immutable afterward. The following reference-typed members may
    /// be null at runtime and consumers must guard accordingly:
    /// <list type="bullet">
    /// <item><description><see cref="CharacterName"/> — null until a character is created for the save.</description></item>
    /// <item><description><see cref="SettlementName"/> — null until a settlement is founded.</description></item>
    /// <item><description><see cref="ThumbnailPath"/> — null when no thumbnail has been captured yet.</description></item>
    /// </list>
    /// Nullable annotations are intentionally omitted: the project does not enable
    /// nullable reference types, so reference types are implicitly nullable.
    /// </remarks>
    public sealed record SaveFileInfo
    {
        /// <summary>Strongly-typed identifier of the save file.</summary>
        public SaveId SaveId { get; init; }

        /// <summary>Steam identifier of the owning account.</summary>
        public ulong SteamId { get; init; }

        /// <summary>Numeric owner identifier for this save (locally minted at save creation, not server-assigned).</summary>
        public uint OwnerId { get; init; }

        /// <summary>User-facing display name of the save slot.</summary>
        public string SaveName { get; init; }

        /// <summary>Name of the player character; may be null before character creation.</summary>
        public string CharacterName { get; init; }

        /// <summary>Name of the player's settlement; may be null before a settlement is founded.</summary>
        public string SettlementName { get; init; }

        /// <summary>Unix timestamp (seconds) when the save was created.</summary>
        public long CreatedAtUnixSec { get; init; }

        /// <summary>Unix timestamp (seconds) when the save was last played.</summary>
        public long LastPlayedAtUnixSec { get; init; }

        /// <summary>Total accumulated playtime for the save, in seconds.</summary>
        public long PlaytimeSeconds { get; init; }

        /// <summary>Schema version the save was written with, used for migration checks.</summary>
        public int SaveVersion { get; init; }

        /// <summary>Backend-defined status string for the save (e.g. active, corrupted).</summary>
        public string SaveStatus { get; init; }

        /// <summary>Filesystem/relative path to the thumbnail image; may be null when none exists.</summary>
        public string ThumbnailPath { get; init; }
    }
}
