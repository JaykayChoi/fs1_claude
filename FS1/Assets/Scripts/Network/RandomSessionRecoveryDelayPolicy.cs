using Cysharp.Threading.Tasks;
using UnityEngine;

namespace FS1.Network
{
    // Production delay policy: pick a uniform random delay in
    // [0..options.JitterMaxMs] ms before continuing the recovery flow.
    //
    // Why "no separate NoDelay class": when options.JitterMaxMs is 0, the
    // `if (maxMs <= 0) return;` guard below short-circuits before Random.Range
    // is ever called, so DelayAsync returns synchronously. Tests build their
    // own SessionRecoveryOptions(0) instance and inject this same class —
    // a dedicated NoSessionRecoveryDelayPolicy would carry no extra
    // information that JitterMaxMs=0 doesn't already convey.
    public sealed class RandomSessionRecoveryDelayPolicy : ISessionRecoveryDelayPolicy
    {
        private readonly SessionRecoveryOptions options;

        public RandomSessionRecoveryDelayPolicy(SessionRecoveryOptions options)
        {
            this.options = options;
        }

        public async UniTask DelayAsync()
        {
            int maxMs = options.JitterMaxMs;
            if (maxMs <= 0)
            {
                return;
            }
            int delay = Random.Range(0, maxMs + 1);
            if (delay > 0)
            {
                await UniTask.Delay(delay);
            }
        }
    }
}
