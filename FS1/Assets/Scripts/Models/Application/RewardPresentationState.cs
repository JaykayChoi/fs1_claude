using FS1.Core.Base;

namespace FS1.Models.Application
{
    // True while the reward-acquired (보상 획득) popup is being presented. The main-quest
    // flow (MainQuestFlowService) defers the NEXT quest's start-dialogue (predialogue) gate
    // until this clears, so the reward popup is dismissed BEFORE the next quest's dialogue
    // opens. The client already holds the next quest (the server advanced it during the
    // reward round-trip) — this state only sequences the UI, it does not fetch anything.
    public interface IReadOnlyRewardPresentationState
    {
        IReadOnlyReactiveProperty<bool> IsPresenting { get; }
    }

    public interface IRewardPresentationState : IReadOnlyRewardPresentationState
    {
        void SetPresenting(bool presenting);
    }

    public sealed class RewardPresentationState : IRewardPresentationState
    {
        private readonly ReactiveProperty<bool> isPresenting = new ReactiveProperty<bool>(false);

        public IReadOnlyReactiveProperty<bool> IsPresenting => isPresenting;

        public void SetPresenting(bool presenting)
        {
            isPresenting.Value = presenting;
        }
    }
}
