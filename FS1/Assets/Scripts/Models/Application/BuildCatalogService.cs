namespace FS1.Models.Application
{
    public sealed class BuildCatalogService : IBuildCatalogService
    {
        private const string BlockerKey = "BuildCatalog";

        private readonly IBuildCatalogState state;
        private readonly IGameplayInputBlockState input;

        public BuildCatalogService(IBuildCatalogState state, IGameplayInputBlockState input)
        {
            this.state = state;
            this.input = input;
        }

        public void Open()
        {
            state.SetOpen(true);
            input.SetMovementBlocker(BlockerKey, true);
            input.SetCameraDragForce(BlockerKey, true);
        }

        public void Close()
        {
            state.SetOpen(false);
            input.SetMovementBlocker(BlockerKey, false);
            input.SetCameraDragForce(BlockerKey, false);
        }
    }
}
