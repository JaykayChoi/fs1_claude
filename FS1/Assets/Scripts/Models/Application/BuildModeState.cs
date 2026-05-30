using FS1.Models;

namespace FS1.Models.Application
{
    /// <summary>
    /// Plain (non-reactive) build mode state. Defaults to <see cref="BuildMode.Dev"/>
    /// and is mutated only through <see cref="IBuildModeService"/>.
    /// </summary>
    public sealed class BuildModeState : IBuildModeState
    {
        public BuildMode Current { get; private set; } = BuildMode.Dev;

        public void SetCurrent(BuildMode mode)
        {
            Current = mode;
        }
    }
}
