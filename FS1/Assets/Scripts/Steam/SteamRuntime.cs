#if FS1_INCLUDE_LOCALBACKEND
// Steamworks.NET is PC-only; its types do not exist on Android/iOS. The offline
// LocalBackend still compiles on mobile, so the SDK reference must be platform-gated.
#if !UNITY_ANDROID && !UNITY_IOS
using Steamworks;
#endif

namespace FS1.Steam
{
    // Single entry point for the Steamworks SDK lifecycle, so FS1.Steam stays the
    // only module that touches the Steamworks API directly (alongside
    // SteamIdProvider / SteamCallbacksDriver). BootstrapController calls
    // SteamRuntime.Init() instead of SteamAPI.Init() to keep that SDK boundary in
    // one place.
    public static class SteamRuntime
    {
        // True only after a successful Init() this session. This is the gate every
        // Steamworks call site must check before touching the SDK: SteamAPI.IsSteamRunning()
        // alone is NOT enough — it reports whether the Steam CLIENT process exists on the
        // machine, which can be true while Init() failed for this app (e.g. a player build
        // without steam_appid.txt). Calling SteamUser.* in that state throws
        // InvalidOperationException from Steamworks.NET's TestIfAvailableClient.
        public static bool IsInitialized { get; private set; }

        // Initializes the Steamworks API. Returns false on failure — non-fatal:
        // ISteamIdProvider falls back to a device-derived mock ID, so the login
        // flow still runs without a Steam client (Editor / CI / dev machines).
        // Thin pass-through to SteamAPI.Init().
        public static bool Init()
        {
#if !UNITY_ANDROID && !UNITY_IOS
            IsInitialized = SteamAPI.Init();
#else
            // No Steamworks SDK on mobile — offline LocalBackend uses the
            // device-derived mock id from SteamIdProvider, so Init is a no-op here.
            IsInitialized = false;
#endif
            return IsInitialized;
        }
    }
}
#endif
