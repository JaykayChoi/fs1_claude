namespace FS1.Network.Backends
{
    /// <summary>
    /// Failure reasons for a new-save creation attempt.
    /// </summary>
    public enum NewSaveError
    {
        /// <summary>The account already holds the maximum allowed number of saves.</summary>
        SaveLimitReached,

        /// <summary>The Steam identifier could not be resolved to an account.</summary>
        SteamIdUnresolved,

        /// <summary>The underlying SQLite store reported an error.</summary>
        SqliteError,
    }

    /// <summary>
    /// Outcome of a request to create a new save.
    /// </summary>
    /// <remarks>
    /// Init-only nominal record so it can be constructed with an object
    /// initializer (e.g. <c>new NewSaveResult { IsSuccess = true, SaveId = id }</c>).
    /// On success, <see cref="SaveId"/> and <see cref="OwnerId"/> are populated and
    /// <see cref="Error"/> is null; on failure, <see cref="Error"/> carries the
    /// reason and the id fields stay null. The nullable value types make the
    /// "absent on the opposite branch" contract explicit at the type level.
    /// </remarks>
    public sealed record NewSaveResult
    {
        /// <summary>True when the save was created successfully.</summary>
        public bool IsSuccess { get; init; }

        /// <summary>The failure reason; null on success.</summary>
        public NewSaveError? Error { get; init; }

        /// <summary>Identifier of the created save; null on failure.</summary>
        public SaveId? SaveId { get; init; }

        /// <summary>Owner identifier assigned to the created save; null on failure.</summary>
        public uint? OwnerId { get; init; }
    }
}
