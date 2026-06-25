using System;
using Cysharp.Threading.Tasks;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend
{
    /// <summary>
    /// Domain backend port for the prologue cutscene (ports-always — gameplay never
    /// calls <c>ILobbyClient</c> directly).
    /// </summary>
    /// <remarks>
    /// One operation: mark the prologue as watched. The server endpoint
    /// (<c>/secure/user/prologueCompleted</c>) and the localbackend impl are both
    /// IDEMPOTENT — the caller fires this fire-and-forget at the cutscene's end and
    /// never blocks game entry on it; a lost call simply replays the prologue on the
    /// next login (the designed at-least-once behavior). Bound at the composition root
    /// to <c>RemotePrologueBackend</c> (server) or <c>LocalPrologueBackend</c>
    /// (localbackend SQLite), exactly like the other domain ports.
    /// </remarks>
    public interface IPrologueBackend
    {
        /// <summary>
        /// Marks the prologue cutscene as watched (idempotent). On success the flag is
        /// persisted (go server users row / localbackend users row) so the next login skips
        /// the prologue; on failure the flag stays 0 and the prologue replays.
        /// </summary>
        UniTask<NetworkResponse<PrologueCompleted>> CompleteAsync(
            Action<PrologueCompleted> onSuccess = null,
            Action<Proto> onError = null);
    }
}
