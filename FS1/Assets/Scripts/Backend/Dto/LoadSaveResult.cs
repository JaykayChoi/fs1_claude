namespace FS1.Backend.Dto
{
    /// <summary>
    /// Failure reasons for a save load attempt.
    /// </summary>
    public enum LoadSaveError
    {
        /// <summary>No save matching the requested id was found.</summary>
        NotFound,

        /// <summary>The save's schema version is incompatible with this client.</summary>
        VersionMismatch,

        /// <summary>The save data failed integrity validation.</summary>
        Corrupted,

        /// <summary>The underlying SQLite store reported an error.</summary>
        SqliteError,

        /// <summary>
        /// The save's DB was written by a NEWER client version (its migration ledger
        /// contains a migration id this build does not ship). The file is left
        /// untouched — the player must update the game. (Steam Cloud cross-version.)
        /// </summary>
        SaveFromNewerVersion,

        /// <summary>
        /// A migration ran but the resulting schema failed the post-migration sanity
        /// check, or the migration itself threw. The pre-migration state is preserved
        /// (never wiped); the player should update/repair. This is the refuse-not-wipe
        /// fail-safe for a deterministic migration bug.
        /// </summary>
        MigrationProducedInvalidSchema,
    }

    /// <summary>
    /// Outcome of a request to load a save.
    /// </summary>
    /// <remarks>
    /// Init-only nominal record so it can be constructed with an object
    /// initializer (e.g. <c>new LoadSaveResult { IsSuccess = true, File = info, SaveBlob = bytes }</c>).
    /// On success, <see cref="File"/> and <see cref="SaveBlob"/> are populated and
    /// <see cref="Error"/> is null; on failure, <see cref="Error"/> carries the
    /// reason and <see cref="File"/>/<see cref="SaveBlob"/> are null. Nullable
    /// annotations are omitted on the reference-typed members because the project
    /// does not enable nullable reference types.
    /// </remarks>
    public sealed record LoadSaveResult
    {
        /// <summary>True when the save was loaded successfully.</summary>
        public bool IsSuccess { get; init; }

        /// <summary>The failure reason; null on success.</summary>
        public LoadSaveError? Error { get; init; }

        /// <summary>Metadata of the loaded save; null on failure.</summary>
        public SaveFileInfo File { get; init; }

        /// <summary>Raw serialized save payload; null on failure.</summary>
        public byte[] SaveBlob { get; init; }
    }
}
