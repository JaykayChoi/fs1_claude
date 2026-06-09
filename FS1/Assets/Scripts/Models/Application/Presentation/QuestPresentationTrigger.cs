namespace FS1.Models.Application.Presentation
{
    // Where in the quest-ready flow a presentation step runs. Only BeforeStartDialogue is
    // WIRED today (YAGNI — spec decision #5); the others are defined so a future tutorial can
    // hook a different point without a signature change to the pipeline/request.
    public enum QuestPresentationTrigger
    {
        BeforeStartDialogue,
        AfterStartDialogue,
        BeforeAccept,
        AfterAccept,
    }
}
