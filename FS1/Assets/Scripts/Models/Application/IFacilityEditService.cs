using FS1.Cms;
using UnityEngine;

namespace FS1.Models.Application
{
    public interface IFacilityEditService
    {
        void Enter(FacilityId facilityId);
        void Exit();
        void SetEditCircle(Vector2 center, float radius);
        void SetEditCircleCenter(Vector2 center);
    }
}
