namespace FS1.Models.Application.Presentation
{
    // Scene identity used by QuestPresentationRequest matching. A string const (not an enum)
    // for parity with the existing scene-name checks in the codebase (e.g.
    // ProjectLifetimeScope.OnSceneLoaded compares scene.name strings).
    public static class SceneKey
    {
        public const string Homestead = "Homestead";

        // Ocean world-map scene. Used by the MQ5 cross-scene guided chain: its Ocean half
        // (Mq5PortSelectPresentationStep) gates on request.SceneKey == SceneKey.Ocean, and
        // OceanQuestEntryPoint passes it to RunPostDialogueGuideAsync on the Ocean resume.
        public const string Ocean = "Ocean";

        // Port (외부 항구) UI-only scene. Used by the MQ5-final (port reward claim) and MQ6
        // (여관 입장) guided steps: both gate on request.SceneKey == SceneKey.Port, and
        // PortQuestEntryPoint passes it to OnSceneReady/OnSceneExited so the generalized
        // start-dialogue gate + post-dialogue guide lane run in PortScene too (not Homestead-only).
        public const string Port = "Port";
    }
}
