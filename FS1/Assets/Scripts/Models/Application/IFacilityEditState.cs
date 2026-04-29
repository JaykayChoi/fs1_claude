using FS1.Cms;

namespace FS1.Models.Application
{
    public interface IFacilityEditState : IReadOnlyFacilityEditState
    {
        void SetEditing(bool value);
        void SetEditingFacilityId(FacilityId id);
        void SetPosition(int x, int y);
    }
}
