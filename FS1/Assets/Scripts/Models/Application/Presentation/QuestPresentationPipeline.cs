using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace FS1.Models.Application.Presentation
{
    // Singleton spine: scene-scoped steps register/unregister themselves; RunAsync selects the
    // matching steps for a request, runs them in Priority order, and is cancellation-aware. It
    // holds steps only between their self-register and self-unregister, so it never retains a dead
    // scene object across an unload.
    public sealed class QuestPresentationPipeline : IQuestPresentationPipeline
    {
        private readonly List<IQuestPresentationStep> steps = new List<IQuestPresentationStep>();

        public void Register(IQuestPresentationStep step)
        {
            if (step != null && !steps.Contains(step))
            {
                steps.Add(step);
            }
        }

        public void Unregister(IQuestPresentationStep step)
        {
            steps.Remove(step);
        }

        public async UniTask RunAsync(QuestPresentationRequest request, CancellationToken ct)
        {
            // Collect matches. A code-driven setup should have at most ONE step per
            // (quest, trigger, scene); more than one means two steps were registered for the same
            // request — run them all by Priority but warn so the mistake is visible.
            List<IQuestPresentationStep> matched = null;
            for (int i = 0; i < steps.Count; i++)
            {
                if (steps[i].CanRun(request))
                {
                    matched ??= new List<IQuestPresentationStep>();
                    matched.Add(steps[i]);
                }
            }
            if (matched == null)
            {
                return;
            }
            if (matched.Count > 1)
            {
                Debug.LogWarning(
                    $"[QuestPresentationPipeline] {matched.Count} steps matched one request "
                    + $"(QuestNo {request.QuestNo.Value}, {request.Trigger}, {request.SceneKey}) "
                    + "— running all by Priority. Expected exactly one in a code-driven setup.");
                matched.Sort((a, b) => a.Priority.CompareTo(b.Priority));
            }

            for (int i = 0; i < matched.Count; i++)
            {
                // Between-steps cancel check.
                ct.ThrowIfCancellationRequested();
                await matched[i].RunAsync(request, ct);
            }

            // Defense-in-depth (consensus fix, part B): a single-step run (the MQ1 case) cancelled
            // exactly as its last step returned still surfaces the cancel to RunReadyGateAsync's
            // OCE branch, even if the step's own cancellation did not throw. Pairs with the binder's
            // ForceEndCinematicToDocked TrySetCanceled — belt-and-suspenders so a cancelled
            // presentation never falls through to opening the dialogue.
            ct.ThrowIfCancellationRequested();
        }
    }
}
