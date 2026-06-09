using System.Threading;
using Cysharp.Threading.Tasks;

namespace FS1.Models.Application.Presentation
{
    // One tutorial / presentation unit. Steps are scene-scoped and self-register to the
    // Singleton IQuestPresentationPipeline on Initialize / unregister on Dispose, so the
    // Singleton never holds a dead scene object across an unload (precedent: OceanRedDotTracker,
    // DialogueService).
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
