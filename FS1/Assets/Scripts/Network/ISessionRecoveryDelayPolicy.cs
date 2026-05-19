using Cysharp.Threading.Tasks;

namespace FS1.Network
{
    // Encapsulates the "how long to wait before retrying the recovery flow"
    // decision. Today the only production implementation is the random jitter
    // strategy (RandomSessionRecoveryDelayPolicy); this interface exists so
    // tests can inject a deterministic policy (e.g. JitterMaxMs=0 → no delay)
    // and so future strategies (exponential backoff, server-driven hints)
    // slot in without touching SessionRecoveryManager.
    public interface ISessionRecoveryDelayPolicy
    {
        UniTask DelayAsync();
    }
}
