namespace FS1.Models.Application
{
    public interface IBuildCatalogState : IReadOnlyBuildCatalogState
    {
        void SetOpen(bool isOpen);
    }
}
