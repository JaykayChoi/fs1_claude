#if !UNITY_EDITOR && !DEVELOPMENT_BUILD
using FS1.Network;

namespace FS1.Backend
{
    // Null Object implementation of IAuthCredentialStore for non-dev player builds
    // (Steam release AND mobile release) where MemoryAuthCredentialStore is
    // #if-gated out (UNITY_EDITOR || DEVELOPMENT_BUILD guard — plaintext password,
    // production-forbidden).
    //
    // EXPLICIT NULL OBJECT PATTERN LABEL — this is NOT a polymorphic instance
    // for Principle 1's purposes (see RALPLAN-DR §1). It exists solely to satisfy
    // LoginViewModel's and SessionRecoveryManager's IAuthCredentialStore ctor
    // dependencies. The dev-credential saving block in LoginViewModel is itself
    // guarded by the dev define, so these no-op bodies are never actually called
    // at runtime; credentials always report absent → no auto re-login,
    // LoginScene fallback. Contains no Steam-specific code, so compiling it into
    // mobile release binaries leaks nothing.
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
