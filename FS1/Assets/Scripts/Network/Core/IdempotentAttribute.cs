using System;

namespace FS1.Network.Core
{
    // Phase I (server-scalability spec AC #27 idempotency criterion):
    //
    // Marker attribute on ILobbyClient request methods that opt into
    // SendWithRetry. SendWithRetry retries on 5xx transient failures with
    // backoff+jitter, which is safe ONLY when the endpoint is idempotent
    // under the failure mode "server received request, performed partial
    // work, then 503 returned to client".
    //
    // Eligible:
    //   (a) READ APIs (*/status, */fetch, */get) — pure reads (e.g.
    //       ILobbyClient.ReqItemStatus, tagged [Idempotent] below).
    //   (b) Uniqueness/availability checks that don't commit on success.
    //
    // NOT eligible:
    //   (c) State-mutating writes (purchase, item consume, mail delete,
    //       guild donation). MUST use bare SendAsync. Adding [Idempotent]
    //       to such a method is an architectural violation — PR review
    //       MUST reject it.
    //
    // Enforcement: code review responsibility. Future static analysis can
    // walk reflection to confirm [Idempotent] is only on read-like methods.
    [AttributeUsage(AttributeTargets.Method, Inherited = true, AllowMultiple = false)]
    public sealed class IdempotentAttribute : Attribute
    {
    }
}
