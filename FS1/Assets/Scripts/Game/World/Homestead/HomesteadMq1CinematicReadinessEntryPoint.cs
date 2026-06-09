using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using VContainer.Unity;

namespace FS1.Game.World.Homestead
{
    // Pre-reveal driver: runs the runner's PrepareBeforeRevealAsync inside the SceneReadinessGate
    // cover (IAsyncStartable runs from the scope build) so the camera snap + ship arm + input lock
    // + HUD defer all land BEFORE the scene is revealed — no camera motion, no ship pop-in, no HUD
    // flash, no interactable window at the instant the cover lifts.
    public sealed class HomesteadMq1CinematicReadinessEntryPoint : IAsyncStartable
    {
        private readonly HomesteadMq1ArrivalCinematicRunner runner;

        public HomesteadMq1CinematicReadinessEntryPoint(HomesteadMq1ArrivalCinematicRunner runner)
        {
            this.runner = runner;
        }

        public async UniTask StartAsync(CancellationToken cancellation)
        {
            try
            {
                await runner.PrepareBeforeRevealAsync(cancellation);
            }
            catch (OperationCanceledException)
            {
                // Scene exited during pre-reveal. The runner's finally already released the
                // readiness token; if it had committed, the scope-teardown Dispose exits cinematic
                // mode. Swallow so the cancel does not surface as a stray startable exception.
            }
        }
    }
}
