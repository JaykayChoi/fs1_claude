using System;

namespace FS1.Network
{
    // Options bag for the session-recovery flow. Today it carries the single
    // jitter ceiling, but it exists as a class (not a raw int) for two reasons:
    //   1. VContainer cannot resolve primitive ctor parameters — wrapping the
    //      value in a class keeps DI registration safe and lets future fields
    //      (max-retries, backoff multiplier, etc.) join without rewriting the
    //      SessionRecoveryManager signature.
    //   2. Tests construct their own options instance with JitterMaxMs=0 to
    //      disable the random delay deterministically; production reads the
    //      ProductionJitterMaxMs constant.
    public sealed class SessionRecoveryOptions
    {
        // 0..ProductionJitterMaxMs ms random delay before the auto re-login
        // step in RunRecoveryAsync. The jitter exists to spread re-login
        // bursts across the time axis when many clients lose their session at
        // the same instant (server restart, gateway reboot, token-policy
        // rollout). Without it a freshly recovered server would face a
        // thundering herd. 500ms was chosen as the smallest band that still
        // visibly desynchronises ~100 simultaneous clients in load tests.
        public const int ProductionJitterMaxMs = 500;

        public int JitterMaxMs { get; }

        public SessionRecoveryOptions(int jitterMaxMs)
        {
            if (jitterMaxMs < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(jitterMaxMs),
                    "JitterMaxMs must be non-negative. Use 0 to disable jitter (typical for tests).");
            }
            JitterMaxMs = jitterMaxMs;
        }
    }
}
