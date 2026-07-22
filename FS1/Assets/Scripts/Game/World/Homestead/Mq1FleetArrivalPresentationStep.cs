using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Models.Application;
using FS1.Models.Application.Presentation;
using VContainer.Unity;

namespace FS1.Game.World.Homestead
{
    // The MQ1 case as a self-registering pipeline step. Scene-scoped: Initialize() registers it to
    // the Singleton pipeline, Dispose() unregisters on scope teardown (so the Singleton never
    // holds a dead scene object after a Home→Ocean unload). It matches ONLY the BeforeStartDialogue
    // trigger on Homestead for MainQuest No.1, and only while the runner CanPlay (armed or eligible).
    public sealed class Mq1FleetArrivalPresentationStep
        : IQuestPresentationStep, IInitializable, IDisposable
    {
        private readonly IQuestPresentationPipeline pipeline;
        private readonly HomesteadMq1ArrivalCinematicRunner runner;
        // Read-only friend-visit state (project-scoped). Gates CanRun off while visiting.
        private readonly IReadOnlyFriendVisitState friendVisitState;

        public Mq1FleetArrivalPresentationStep(
            IQuestPresentationPipeline pipeline,
            HomesteadMq1ArrivalCinematicRunner runner,
            IReadOnlyFriendVisitState friendVisitState)
        {
            this.pipeline = pipeline;
            this.runner = runner;
            this.friendVisitState = friendVisitState;
        }

        // Single step today, but a stable priority keeps ordering deterministic if more steps land.
        public int Priority => 100;

        public void Initialize()
        {
            pipeline.Register(this);
        }

        public void Dispose()
        {
            pipeline.Unregister(this);
        }

        public bool CanRun(QuestPresentationRequest request)
        {
            // VISITOR READ-ONLY: never run an own-player main-quest tutorial in a friend's homestead.
            if (friendVisitState != null && friendVisitState.IsVisiting)
            {
                return false;
            }
            return request.Trigger == QuestPresentationTrigger.BeforeStartDialogue
                && request.SceneKey == SceneKey.Homestead
                && request.QuestNo.Value == MainQuestNos.FleetArrival
                && runner.CanPlay();
        }

        public UniTask RunAsync(QuestPresentationRequest request, CancellationToken ct)
        {
            return runner.PlayAsync(ct);
        }
    }
}
