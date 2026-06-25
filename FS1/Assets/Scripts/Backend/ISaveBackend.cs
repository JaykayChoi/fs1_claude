using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend.Dto;

namespace FS1.Backend
{
    /// <summary>
    /// Abstraction over the save-game persistence layer.
    /// </summary>
    /// <remarks>
    /// The implementation is local (on-device SQLite); the interface is still async
    /// (<see cref="UniTask"/>) with a <see cref="CancellationToken"/> so callers
    /// (e.g. UI flows) can abort long operations.
    /// </remarks>
    public interface ISaveBackend
    {
        /// <summary>
        /// True when the most-recently-opened per-user DB was judged unusable for a
        /// VERSION reason — written by a NEWER client (Steam Cloud cross-version), or a
        /// migration failed / produced an invalid schema — and was therefore left
        /// untouched (refuse-and-preserve). <see cref="ListSavesAsync"/> returns an empty
        /// list in that case (it cannot carry an error), so the UI reads this to show an
        /// "update / repair" prompt instead of a misleading "no saves". False in every
        /// normal case (and trivially false in non-localbackend builds).
        /// </summary>
        bool IsOpenedDbUnreadableForVersion { get; }

        /// <summary>
        /// Lists all saves owned by the given Steam account.
        /// </summary>
        /// <param name="steamId">Steam identifier whose saves should be listed.</param>
        /// <param name="ct">Token used to cancel the operation.</param>
        /// <returns>A read-only list of save metadata; empty when none exist.</returns>
        UniTask<IReadOnlyList<SaveFileInfo>> ListSavesAsync(ulong steamId, CancellationToken ct);

        /// <summary>
        /// Creates a new, empty save for the given Steam account.
        /// </summary>
        /// <param name="steamId">Steam identifier that will own the new save.</param>
        /// <param name="ct">Token used to cancel the operation.</param>
        /// <returns>The creation outcome, including the new id on success.</returns>
        UniTask<NewSaveResult> CreateNewSaveAsync(ulong steamId, CancellationToken ct);

        /// <summary>
        /// Loads a save by its identifier.
        /// </summary>
        /// <param name="saveId">Identifier of the save to load.</param>
        /// <param name="ct">Token used to cancel the operation.</param>
        /// <returns>The load outcome, including metadata and blob on success.</returns>
        UniTask<LoadSaveResult> LoadSaveAsync(SaveId saveId, CancellationToken ct);

        /// <summary>
        /// Deletes a save by its identifier.
        /// </summary>
        /// <param name="saveId">Identifier of the save to delete.</param>
        /// <param name="ct">Token used to cancel the operation.</param>
        UniTask DeleteSaveAsync(SaveId saveId, CancellationToken ct);

        /// <summary>
        /// Deletes the ENTIRE per-user database file(s) for the given Steam account —
        /// the main DB plus its backup / pre-migration snapshot / WAL sidecars — and
        /// clears any open connection and version-refusal verdict.
        /// </summary>
        /// <remarks>
        /// Unlike <see cref="DeleteSaveAsync"/> (which deletes one slot row and needs a
        /// readable DB), this discards the whole file set even when the DB was refused
        /// at open for a VERSION reason (<see cref="IsOpenedDbUnreadableForVersion"/>).
        /// The login flow calls it to silently discard a save this build cannot open
        /// instead of prompting the player; the next open recreates a fresh empty DB.
        /// Localbackend (Steam) only — there is no Remote counterpart.
        /// </remarks>
        /// <param name="steamId">Steam identifier whose database files should be deleted.</param>
        /// <param name="ct">Token used to cancel the operation.</param>
        UniTask DeleteDatabaseFilesAsync(ulong steamId, CancellationToken ct);

        /// <summary>
        /// Persists the current in-memory game state to the active save slot.
        /// </summary>
        /// <param name="ct">Token used to cancel the operation.</param>
        UniTask AutoSaveAsync(CancellationToken ct);

        /// <summary>
        /// Accumulates active-gameplay playtime onto the currently active save.
        /// </summary>
        /// <remarks>
        /// Localbackend (Steam) only — there is no Remote counterpart. The implementation does a
        /// single lightweight <c>users</c> UPDATE
        /// (<c>playtime_seconds += deltaSeconds</c>, <c>last_played_at = now</c>) with NO
        /// save-blob write and NO rolling-backup (<c>.bak</c>) refresh: playtime persistence
        /// is deliberately decoupled from the encrypted backup so the periodic (~60s) tick
        /// stays cheap. <paramref name="deltaSeconds"/> is the active seconds elapsed since
        /// the previous flush; a value &lt;= 0 is a no-op.
        /// </remarks>
        /// <param name="deltaSeconds">Active gameplay seconds to add (&gt;= 0).</param>
        /// <param name="ct">Token used to cancel the operation.</param>
        UniTask UpdatePlaytimeAsync(long deltaSeconds, CancellationToken ct);
    }
}
