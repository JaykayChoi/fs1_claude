namespace FS1.Models.Application.Presentation
{
    // Scene identity used by QuestPresentationRequest matching. A string const (not an enum)
    // for parity with the existing scene-name checks in the codebase (e.g.
    // ProjectLifetimeScope.OnSceneLoaded compares scene.name strings).
    public static class SceneKey
    {
        public const string Homestead = "Homestead";
    }
}
