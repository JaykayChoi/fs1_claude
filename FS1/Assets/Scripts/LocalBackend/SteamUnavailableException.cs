#if FS1_INCLUDE_LOCALBACKEND
using System;

namespace FS1.LocalBackend
{
    // Thrown by ISteamIdProvider.GetSteamIdAsync when even the mock fallback
    // cannot produce a valid Steam ID (e.g. SystemInfo.deviceUniqueIdentifier
    // returns an empty string and the hash collapses to zero after clamping).
    // In practice this path should never trigger, but the sealed exception type
    // exists so callers can catch the specific failure distinct from other IOE.
    public sealed class SteamUnavailableException : Exception
    {
        public SteamUnavailableException(string message)
            : base(message)
        {
        }

        public SteamUnavailableException(string message, Exception inner)
            : base(message, inner)
        {
        }
    }
}
#endif
