#if FS1_INCLUDE_LOCALBACKEND
using Steamworks;
using UnityEngine;

namespace FS1.LocalBackend
{
    // MonoBehaviour that drives the Steamworks callback pump every frame.
    // SteamAPI.RunCallbacks() must be called on the main thread once per frame
    // for Steamworks events (achievements, overlays, lobby callbacks, etc.) to
    // fire. This component is the sole owner of that per-frame call.
    //
    // Registration (Phase 4 DI wiring — deferred):
    //   builder.RegisterComponentOnNewGameObject<SteamCallbacksDriver>(Lifetime.Singleton)
    //       .DontDestroyOnLoad();
    //
    // Gating condition: compiled and registered whenever Steamworks is active
    // (i.e. FS1_STEAM_RELEASE || (FS1_INCLUDE_LOCALBACKEND && (UNITY_EDITOR ||
    // DEVELOPMENT_BUILD))). The MonoBehaviour is NOT instantiated by LocalBackend's
    // ctor — DI_GUIDE Rule 3: no side-effects in constructors of DI-resolved types.
    public sealed class SteamCallbacksDriver : MonoBehaviour
    {
        private void Update()
        {
            // Pump all pending Steamworks callbacks for this frame. Must be
            // called on the main thread; MonoBehaviour.Update() guarantees that.
            SteamAPI.RunCallbacks();
        }
    }
}
#endif
