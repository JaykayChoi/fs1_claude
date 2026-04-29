using FS1.Cms;

namespace FS1.Models.Application
{
    public interface IFacilityEditService
    {
        void Enter(FacilityId facilityId);
        void Exit();
    }
}
