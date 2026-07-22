using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Models.Application;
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
        // Read-only friend-visit state (project-scoped). While visiting a friend's homestead the MQ1
        // cinematic pre-reveal is skipped entirely — see StartAsync.
        private readonly IReadOnlyFriendVisitState friendVisitState;

        public HomesteadMq1CinematicReadinessEntryPoint(
            HomesteadMq1ArrivalCinematicRunner runner, IReadOnlyFriendVisitState friendVisitState)
        {
            this.runner = runner;
            this.friendVisitState = friendVisitState;
        }

        public async UniTask StartAsync(CancellationToken cancellation)
        {
            // VISITOR READ-ONLY: the MQ1 fleet-arrival cinematic is an own-player tutorial. While
            // visiting it must not run — and critically, HomesteadLifetimeScope's build callback SKIPS
            // the runner's BeginReadiness() in visitor mode (the hard readiness invariant), so there
            // is NO readiness token to release. Returning immediately avoids arming the cinematic on
            // the friend's map and avoids PrepareBeforeRevealAsync's finally marking a null/absent
            // token. The own homestead rebuild after go-home runs this in its active form.
            if (friendVisitState != null && friendVisitState.IsVisiting)
            {
                return;
            }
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
