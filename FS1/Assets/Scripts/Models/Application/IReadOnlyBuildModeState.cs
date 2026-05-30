using FS1.Models;

namespace FS1.Models.Application
{
    public interface IReadOnlyBuildModeState
    {
        BuildMode Current { get; }
    }
}
