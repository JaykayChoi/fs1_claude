#if FS1_INCLUDE_LOCALBACKEND
using System;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;

namespace FS1.Backend.Local
{
    // The shared localbackend reject builder — the single place every Local*Backend failure
    // goes through (the typed Reject* helpers in each backend delegate here).
    //
    // Why this exists: online, NetworkClientBase.HandleError fires OnServerError for any
    // 4xx whose Proto.Handle != None, and ServerErrorService turns that into the
    // localized toast / close / re-login UX. The localbackend backends never pass through
    // NetworkClientBase, so before this helper a reject carried Handle = None (the Proto
    // ctor default) and reached nobody — the player saw NOTHING on e.g.
    // ItemLimitExceeded. This helper restores the server-mode UX by (1) resolving the
    // code's Handle from the client-side ErrorInfoHandler table (the same table the go
    // server mirrors) and (2) publishing the Proto on NetworkEventBus, where
    // ServerErrorService subscribes (its localbackend bridge — nothing else publishes Proto
    // on the bus, so online double-handling is impossible).
    public static class LocalReject
    {
        // Builds a typed failure: one shared Proto carries the reject code to the
        // onError callback, the response's ErrorData.Info, AND (when user-facing) the
        // NetworkEventBus, so a caller inspecting any of the three sees the same code.
        public static NetworkResponse<T> Create<T>(
            NetworkEventBus eventBus, EErrorCode code, Action<Proto> onError)
        {
            var proto = new Proto { Code = code, Handle = LocalBackendHandle(code) };

            // Mirror the online gate (HandleError fires OnServerError only for
            // Handle != None): None-mapped codes (ArriveTooEarly, PathUnreachable, …)
            // stay silent — their callers handle them contextually via onError.
            if (proto.Handle != EErrorHandle.None)
            {
                eventBus.Publish<Proto>(proto);
            }

            onError?.Invoke(proto);
            return new NetworkResponse<T>
            {
                IsSuccess = false,
                ErrorData = new Error { Info = proto },
            };
        }

        // The localbackend Handle policy: None passes through; EVERY other handle is
        // CLAMPED to Toast — not just the Close/Login values that exist today. A
        // handle added to the enum later (e.g. a hypothetical Popup) would also
        // collapse to Toast here, deliberately: in localbackend, a toast is the only
        // always-safe surface, and a louder reaction should be opted into
        // explicitly, not inherited from the online mapping. Rationale for the two
        // current downgrades — Close-mapped codes (InvalidParam / InvalidState)
        // are the freshness-guard / tx-throw rejects, and quitting the app 2s
        // after a recoverable single-player reject is excessive; Login is
        // meaningless with no server session to re-establish (no local backend
        // emits a Login-mapped code today). The player still sees the localized
        // toast, so no reject is silently swallowed.
        private static EErrorHandle LocalBackendHandle(EErrorCode code)
        {
            var handle = ErrorInfoHandler.GetErrorHandle(code);
            return handle == EErrorHandle.None ? EErrorHandle.None : EErrorHandle.Toast;
        }
    }
}
#endif
