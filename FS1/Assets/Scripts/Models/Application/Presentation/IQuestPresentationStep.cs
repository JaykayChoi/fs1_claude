using System.Threading;
using Cysharp.Threading.Tasks;

namespace FS1.Models.Application.Presentation
{
    // One tutorial / presentation unit. Steps are scene-scoped and self-register to the
    // Singleton IQuestPresentationPipeline on Initialize / unregister on Dispose, so the
    // Singleton never holds a dead scene object across an unload (precedent:
    // HomesteadOceanButtonRedDotChecker, DialogueService).
    //
    // ADDING A TUTORIAL: copy the reference implementation that matches the shape and adjust —
    //   - cinematic (camera / scene actors, pre-reveal readiness gate):
    //     Mq1FleetArrivalPresentationStep + HomesteadMq1ArrivalCinematicRunner.
    //   - guided click-chain (input lock + per-stage highlight funnel):
    //     MqPlaceFacilityPresentationStep (+ TutorialGuideState, TutorialGuideOverlayView).
    // Register the step Scoped (RegisterEntryPoint) in the host scene's LifetimeScope. Wired
    // triggers — both fired by MainQuestFlowService for EVERY quest (a step's CanRun decides
    // whether anything runs): BeforeStartDialogue (awaited before the start dialogue opens) and
    // AfterStartDialogue (fired on dialogue close AND re-fired on scene entry while the quest is
    // InProgress — the resume path). Per-quest pacing values go to TutorialConfig.asset
    // (ITutorialConfig); never add "tutorial seen" flags — progress IS quest state.
    public interface IQuestPresentationStep
    {
        // Lower Priority runs first. Used only to order steps if (by registration mistake) more
        // than one matches a single request.
        int Priority { get; }

        // True if this step should run for the given request.
        bool CanRun(QuestPresentationRequest request);

        // Runs the presentation. MUST honor ct — a scene exit cancels mid-presentation, and the
        // resulting OperationCanceledException must be allowed to propagate (it gates the caller).
        UniTask RunAsync(QuestPresentationRequest request, CancellationToken ct);
    }
}
