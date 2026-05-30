using FS1.Models;

namespace FS1.Models.Application
{
    public interface IBuildModeState : IReadOnlyBuildModeState
    {
        void SetCurrent(BuildMode mode);
    }
}
