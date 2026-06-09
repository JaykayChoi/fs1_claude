using FS1.Core.Base;

namespace FS1.Models.Application
{
    // Whether the MainView HUD's quest section is force-hidden by a presentation flow.
    // This is a GAMEPLAY-affecting display lock (it hides a HUD region while a scripted
    // sequence runs), so per CLIENT_RULE it lives in Application State and is mutated through
    // an Application Service (MainQuestFlowService), not inside a ViewModel.
    //
    // Used by the MQ1 fleet-arrival tutorial: the quest section must be hidden for the entire
    // pre-dialogue window and revealed the instant the start dialogue closes. The hide MUST be
    // set BEFORE the HUD is first created (the HUD creation is deferred until the cinematic
    // ends) so the quest section never flashes visible then disappears.
    //
    // Slim single-value state → read-only interface, writable interface, and the sealed class
    // all live in this one file (CLIENT_RULE "State convention slimming").
    public interface IReadOnlyQuestHudSectionState
    {
        IReadOnlyReactiveProperty<bool> IsHidden { get; }
    }

    public interface IQuestHudSectionState : IReadOnlyQuestHudSectionState
    {
        void SetHidden(bool hidden);
    }

    public sealed class QuestHudSectionState : IQuestHudSectionState
    {
        private readonly ReactiveProperty<bool> isHidden = new ReactiveProperty<bool>(false);

        public IReadOnlyReactiveProperty<bool> IsHidden => isHidden;

        public void SetHidden(bool hidden)
        {
            isHidden.Value = hidden;
        }
    }
}
