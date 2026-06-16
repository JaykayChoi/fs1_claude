namespace FS1.Core.Navigation
{
    /// <summary>
    /// Canonical scene-name constants — the single source of truth for every
    /// scene-name string used in load calls and active-scene comparisons.
    /// A scene rename must touch only this file and Build Settings.
    /// </summary>
    public static class SceneNames
    {
        public const string Bootstrap = "BootstrapScene";
        public const string Login = "LoginScene";
        public const string Homestead = "HomesteadScene";
        public const string Ocean = "OceanScene";
        public const string Port = "PortScene";
    }
}
