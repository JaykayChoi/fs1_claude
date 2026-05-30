#if FS1_INCLUDE_LOCALBACKEND
using Steamworks;

namespace FS1.Steam
{
    // Single entry point for the Steamworks SDK lifecycle, so FS1.Steam stays the
    // only module that touches the Steamworks API directly (alongside
    // SteamIdProvider / SteamCallbacksDriver). BootstrapController calls
    // SteamRuntime.Init() instead of SteamAPI.Init() to keep that SDK boundary in
    // one place.
    public static class SteamRuntime
    {
        // Initializes the Steamworks API. Returns false on failure — non-fatal:
        // ISteamIdProvider falls back to a device-derived mock ID, so the login
        // flow still runs without a Steam client (Editor / CI / dev machines).
        // Thin pass-through to SteamAPI.Init().
        public static bool Init()
        {
            return SteamAPI.Init();
        }
    }
}
#endif
