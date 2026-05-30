using FS1.Models;

namespace FS1.Models.Application
{
    /// <summary>
    /// Applies the active build mode to <see cref="IBuildModeState"/>.
    /// </summary>
    public sealed class BuildModeService : IBuildModeService
    {
        private readonly IBuildModeState buildModeState;

        public BuildModeService(IBuildModeState buildModeState)
        {
            this.buildModeState = buildModeState;
        }

        public void Apply(BuildMode mode)
        {
            buildModeState.SetCurrent(mode);
        }
    }
}
