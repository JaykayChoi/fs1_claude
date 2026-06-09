using FS1.Cms;

namespace FS1.Models.Application.Presentation
{
    // Immutable description of a quest-ready presentation opportunity, passed to every
    // registered step's CanRun / RunAsync. A step matches on the tuple (QuestNo, Trigger,
    // SceneKey). MainQuestNo is the CMS typed-int struct (FS1.Cms).
    public readonly struct QuestPresentationRequest
    {
        public MainQuestNo QuestNo { get; }
        public QuestPresentationTrigger Trigger { get; }
        public string SceneKey { get; }

        public QuestPresentationRequest(
            MainQuestNo questNo, QuestPresentationTrigger trigger, string sceneKey)
        {
            QuestNo = questNo;
            Trigger = trigger;
            SceneKey = sceneKey;
        }
    }
}
