using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace FS1.Models.Application
{
    /// <summary>
    /// Read-only face of the scene-readiness gate. The login transition coordinator
    /// (GameSceneService) consumes only this awaitable; loaders mutate through the
    /// writable ISceneReadinessGate. Kept non-empty (the awaiter lives here) so the
    /// As&lt;IReadOnlySceneReadinessGate&gt;() registration is meaningful.
    /// </summary>
    public interface IReadOnlySceneReadinessGate
    {
        /// <summary>
        /// Completes when every pending token has been marked ready. Throws the
        /// captured load exception if any token was marked failed, throws
        /// TimeoutException after SceneReadinessGateOptions.TimeoutMs, and lets
        /// OperationCanceledException propagate when ct is cancelled. Completes
        /// immediately when zero tokens are pending.
        /// </summary>
        UniTask WaitUntilReadyAsync(CancellationToken ct);
    }

    /// <summary>
    /// Writable face used by the self-registering async visual loaders
    /// (FacilitySpawner, PlayerController, HomesteadFenceBinder, HomesteadShipArrivalBinder,
    /// and OceanSceneManager). Each registers a pending token synchronously in the scene
    /// build-callback window, then reports ready/failed at its true completion point.
    /// </summary>
    public interface ISceneReadinessGate : IReadOnlySceneReadinessGate
    {
        object RegisterPending(string debugName);
        void MarkReady(object token);
        void MarkFailed(object token, Exception ex);
        void Reset();
    }

    /// <summary>
    /// Aggregate, self-registering readiness gate. Loaders register a pending token
    /// at the synchronous registration window; the gate's awaitable completes only
    /// once every token is ready, surfaces a TimeoutException on a hang, and rethrows
    /// the first captured load exception on a hard failure. Because the gate is a
    /// ProjectLifetimeScope singleton it spans the LoginScene→HomesteadScene boundary
    /// and outlives any one scene, so Reset() MUST be called between attempts or stale
    /// tokens leak across retries.
    /// </summary>
    public sealed class SceneReadinessGate : ISceneReadinessGate
    {
        // Timeout budget, supplied via an options class so no primitive ctor param
        // reaches VContainer (DI_GUIDE Rule 1 — a raw int would fatal Awake).
        private readonly SceneReadinessGateOptions options;

        // Pending tokens keyed by identity, valued by debug name. MarkReady/MarkFailed stay
        // idempotent (Dictionary.Remove on an absent key is a no-op — a double-MarkReady, which
        // FacilitySpawner can trigger, or a mark on an already-removed token does nothing), and a
        // timeout can name exactly which loaders never reported. A raw int counter could go
        // negative and either hang forever or complete early; the keyed set makes both impossible.
        private readonly Dictionary<object, string> pending = new Dictionary<object, string>();

        // The single awaitable the coordinator consumes. Recreated by Reset() so each
        // transition attempt gets a fresh, un-completed source.
        private UniTaskCompletionSource completionSource = new UniTaskCompletionSource();

        // First captured load failure. Held as ExceptionDispatchInfo so the original
        // stack is preserved when rethrown from WaitUntilReadyAsync.
        private ExceptionDispatchInfo failure;

        public SceneReadinessGate(SceneReadinessGateOptions options)
        {
            this.options = options;
        }

        public object RegisterPending(string debugName)
        {
            // Identity token — the loader holds it and passes it back on completion. debugName
            // is retained only to name the loader in a timeout diagnostic (no per-success log).
            var token = new object();
            pending[token] = debugName;
            return token;
        }

        public void MarkReady(object token)
        {
            // Idempotent: Remove returns false when the token was already removed
            // (double-MarkReady guard) — do nothing further in that case.
            if (token == null || !pending.Remove(token))
            {
                return;
            }
            TryComplete();
        }

        public void MarkFailed(object token, Exception ex)
        {
            // Capture the FIRST failure only; later failures during the same teardown
            // are ignored so the original cause is the one surfaced to the user.
            if (failure == null && ex != null)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
            // Remove the token regardless so the pending set can still drain; the
            // captured failure makes WaitUntilReadyAsync throw rather than complete.
            if (token != null)
            {
                pending.Remove(token);
            }
            UnityEngine.Debug.LogWarning(
                $"[SceneReadinessGate] MarkFailed: {ex?.Message}");
            // Unblock the awaiter WITHOUT faulting the completion source — WaitUntilReadyAsync
            // surfaces the captured failure via failure.Throw() after the wait. Faulting the
            // source instead would leave it unobserved (logging a stray UniTask exception)
            // whenever the failure is captured BEFORE the coordinator starts awaiting — e.g. a
            // loader that fast-fails synchronously inside the scene build-callback window.
            completionSource.TrySetResult();
        }

        public async UniTask WaitUntilReadyAsync(CancellationToken ct)
        {
            // Top-checks BEFORE awaiting: a failure captured during the synchronous
            // registration window must throw here, and a zero-pending gate must complete
            // immediately (the completion source is only TrySetResult'd inside
            // TryComplete, which never fired if nothing was ever pending).
            failure?.Throw();
            if (pending.Count == 0)
            {
                return;
            }

            UniTask completionTask = completionSource.Task;

            // Race the completion against a timeout. ct is honored by UniTask.Delay so a
            // coordinator-owned cancel propagates as OperationCanceledException.
            int winner = await UniTask.WhenAny(
                completionTask,
                UniTask.Delay(options.TimeoutMs, cancellationToken: ct));

            if (winner != 0)
            {
                // The delay won — the loaders did not all report in time. A hang.
                throw new TimeoutException(
                    $"[SceneReadinessGate] Timed out after {options.TimeoutMs} ms with "
                    + $"{pending.Count} loader(s) still pending: "
                    + $"{string.Join(", ", pending.Values)}.");
            }

            // The completion branch won (TrySetResult — by TryComplete on full drain, or by
            // MarkFailed to unblock). Surface a failure captured DURING the wait: WhenAny's int
            // result never rethrows, and the source is intentionally never faulted (so it can
            // never go unobserved), so the captured ExceptionDispatchInfo is the single source
            // of truth for a hard load failure.
            failure?.Throw();
        }

        public void Reset()
        {
            // Fresh state for a new transition attempt. The completion source cannot be
            // reused after it has been completed/faulted, so it is recreated; stale
            // pending tokens and any captured failure are cleared so a retry is clean.
            pending.Clear();
            failure = null;
            completionSource = new UniTaskCompletionSource();
        }

        private void TryComplete()
        {
            // Only signal success when the set has fully drained AND no failure was
            // captured. On a captured failure MarkFailed already unblocked the source via
            // TrySetResult, and WaitUntilReadyAsync surfaces it via failure.Throw().
            if (pending.Count == 0 && failure == null)
            {
                completionSource.TrySetResult();
            }
        }
    }

    /// <summary>
    /// Timeout configuration for SceneReadinessGate. A dedicated options class (not a
    /// raw int ctor param) because VContainer cannot resolve primitives — a bare
    /// int timeoutMs would fatal ProjectLifetimeScope.Awake (DI_GUIDE Rule 1, the
    /// SessionRecovery reference incident). Registered via RegisterInstance.
    /// </summary>
    public sealed class SceneReadinessGateOptions
    {
        // Milliseconds the gate waits for all loaders before declaring a hang. The
        // exact budget is QA-tunable; 15000 ms is a generous default that detects a
        // genuine hang without tripping on a slow-but-progressing load.
        public int TimeoutMs { get; }

        public SceneReadinessGateOptions(int timeoutMs)
        {
            TimeoutMs = timeoutMs;
        }
    }
}
