#if FS1_INCLUDE_LOCALBACKEND
using System.Threading;
using Cysharp.Threading.Tasks;

namespace FS1.LocalBackend
{
    // Abstracts Steam ID resolution so LocalAuthBackend and LoginView can obtain
    // the Steam user ID without depending directly on SteamAPI. The single
    // concrete implementation (SteamIdProvider) has an internal real/mock branch:
    // real when SteamAPI is running, mock (SHA-256 of deviceUniqueIdentifier)
    // when Steam is unavailable (Editor without Steam, CI, dev machines without
    // a Steam client).
    //
    // Throws SteamUnavailableException if even the mock path cannot produce a
    // non-zero ID.
    public interface ISteamIdProvider
    {
        // Returns the active Steam user ID (ulong). Never returns 0.
        // Throws SteamUnavailableException if no ID can be determined.
        UniTask<ulong> GetSteamIdAsync(CancellationToken ct);
    }
}
#endif
