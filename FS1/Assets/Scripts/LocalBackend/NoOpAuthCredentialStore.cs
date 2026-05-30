#if FS1_STEAM_RELEASE
using FS1.Network;

namespace FS1.LocalBackend
{
    // Null Object implementation of IAuthCredentialStore for the Steam release
    // build target (FS1_STEAM_RELEASE = FS1_INCLUDE_LOCALBACKEND && !UNITY_EDITOR
    // && !DEVELOPMENT_BUILD).
    //
    // EXPLICIT NULL OBJECT PATTERN LABEL — this is NOT a polymorphic instance
    // for Principle 1's purposes (see RALPLAN-DR §1). It exists solely to satisfy
    // LoginViewModel's and SessionRecoveryManager's IAuthCredentialStore ctor
    // dependencies in the Steam release build where MemoryAuthCredentialStore is
    // #if-gated out (UNITY_EDITOR || DEVELOPMENT_BUILD guard). The dev-credential
    // saving block in LoginViewModel is itself guarded by the same define, so
    // these no-op bodies will never actually be called at runtime in a Steam
    // release build.
    //
    // Mobile builds: the outer #if FS1_STEAM_RELEASE is OFF (FS1_INCLUDE_LOCALBACKEND
    // is OFF on Mobile), so this class is physically absent from Mobile binaries —
    // defense-in-depth against Steam-release-only code leaking into non-Steam builds.
    public sealed class NoOpAuthCredentialStore : IAuthCredentialStore
    {
        // Steam release builds never persist dev credentials; always report absent.
        public bool HasDevCredential => false;

        // No-op: dev credential saving is guarded at call sites by
        // #if UNITY_EDITOR || DEVELOPMENT_BUILD, so this body is never reached
        // in a Steam release build.
        public void SaveDevCredential(string account, string password)
        {
        }

        // Always reports no credential found; SessionRecoveryManager will fall
        // through to the Steam-mode early-return guard before reaching this path
        // (IReadOnlyBuildModeState.Current == BuildMode.Steam → return).
        public bool TryGetDevCredential(out string account, out string password)
        {
            account = null;
            password = null;
            return false;
        }

        // No-op: nothing stored to clear.
        public void Clear()
        {
        }
    }
}
#endif
