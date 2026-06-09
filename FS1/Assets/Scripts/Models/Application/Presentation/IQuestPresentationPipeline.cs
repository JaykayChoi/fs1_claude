using System.Threading;
using Cysharp.Threading.Tasks;

namespace FS1.Models.Application.Presentation
{
    // The Singleton spine MainQuestFlowService talks to. It knows nothing about ships/cameras/
    // HUD — only abstract steps. Scene-scoped steps Register on Initialize / Unregister on Dispose.
    public interface IQuestPresentationPipeline
    {
        void Register(IQuestPresentationStep step);
        void Unregister(IQuestPresentationStep step);

        // Runs every step whose CanRun(request) is true, in Priority order, sequentially.
        // Cancellation-aware: throws OperationCanceledException if ct trips (between steps and
        // once more after the loop). Returns immediately when no step matches.
        UniTask RunAsync(QuestPresentationRequest request, CancellationToken ct);
    }
}
