using FS1.Models;

namespace FS1.Models.Application
{
    public interface IBuildModeService
    {
        void Apply(BuildMode mode);
    }
}
