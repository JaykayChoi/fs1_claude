#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
// Steamworks.NET is PC-only; gated so the offline LocalBackend still compiles on mobile.
#if !UNITY_ANDROID && !UNITY_IOS
using Steamworks;
#endif
using UnityEngine;

namespace FS1.Steam
{
    // Single implementation of ISteamIdProvider with an internal real/mock branch.
    //
    // Real path: SteamAPI.IsSteamRunning() && SteamUser.GetSteamID().m_SteamID != 0.
    //   Requires SteamAPI.Init() to have been called in BootstrapController and the
    //   Steam client to be running.
    //
    // Mock path: SHA-256 of SystemInfo.deviceUniqueIdentifier, truncated to ulong.
    //   Used in the Unity Editor without a running Steam client, on CI, and on
    //   developer machines where Steam is not installed. The mock ID is deterministic
    //   per device, which means saves created in Editor mode persist across sessions
    //   (same mock ID → same users rows).
    //
    // Throws SteamUnavailableException only if the mock path also cannot produce a
    // non-zero value (extremely unlikely — deviceUniqueIdentifier is "00000..." only
    // on very old emulators).
    public sealed class SteamIdProvider : ISteamIdProvider
    {
        public UniTask<ulong> GetSteamIdAsync(CancellationToken ct)
        {
            // Real Steam id path is PC-only (Steamworks.NET). On Android/iOS there is
            // no Steam client, so the mock device-derived id below is the only path.
#if !UNITY_ANDROID && !UNITY_IOS
            // SteamRuntime.IsInitialized must gate the real path: IsSteamRunning()
            // only says the Steam client process exists on the machine, and is true
            // even when SteamAPI.Init() failed for this app (e.g. a player build
            // missing steam_appid.txt) — in that state SteamUser.GetSteamID()
            // throws instead of returning 0.
            if (SteamRuntime.IsInitialized && SteamAPI.IsSteamRunning())
            {
                var sid = SteamUser.GetSteamID().m_SteamID;
                if (sid != 0)
                {
                    return UniTask.FromResult(sid);
                }
                // Steam is running but GetSteamID returned 0 — this can happen
                // briefly on init; fall through to the mock rather than blocking.
                Debug.LogWarning("[SteamIdProvider] SteamAPI running but GetSteamID returned 0; using mock.");
            }
#endif

            // Mock: hash the device identifier so the value is stable across
            // Editor sessions on the same machine. BitConverter.ToUInt64 reads
            // the first 8 bytes of the 32-byte SHA-256 digest.
            // SHA256.HashData is .NET 5+ and not available on Unity Mono; use
            // SHA256.Create() + ComputeHash() which work on all Unity targets.
            byte[] rawBytes = Encoding.UTF8.GetBytes(SystemInfo.deviceUniqueIdentifier);
            byte[] bytes;
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            {
                bytes = sha.ComputeHash(rawBytes);
            }
            ulong mock = BitConverter.ToUInt64(bytes, 0);

            // Clamp away the 0 sentinel — 0 is used in SQLite queries and
            // error paths to mean "no owner". Use 1 as the fallback; any
            // non-zero value is valid as a mock Steam ID.
            if (mock == 0)
            {
                mock = 1;
            }

            Debug.LogWarning($"[SteamIdProvider] Steam unavailable, using mock steamID={mock}");
            return UniTask.FromResult(mock);
        }
    }
}
#endif
