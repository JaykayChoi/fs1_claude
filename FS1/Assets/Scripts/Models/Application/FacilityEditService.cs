using FS1.Cms;

namespace FS1.Models.Application
{
    public sealed class FacilityEditService : IFacilityEditService
    {
        private readonly IFacilityEditState state;
        private readonly IBuildCatalogService buildCatalogService;

        public FacilityEditService(IFacilityEditState state, IBuildCatalogService buildCatalogService)
        {
            this.state = state;
            this.buildCatalogService = buildCatalogService;
        }

        public void Enter(FacilityId facilityId)
        {
            state.SetEditingFacilityId(facilityId);
            state.SetEditing(true);
            buildCatalogService.Open();
        }

        public void Exit()
        {
            state.SetEditing(false);
            state.SetEditingFacilityId(default);
            // Build catalog intentionally NOT closed — stays open after edit mode ends.
        }
    }
}
