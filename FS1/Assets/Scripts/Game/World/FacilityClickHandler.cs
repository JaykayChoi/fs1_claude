using System;
using FS1.Cms;
using UnityEngine;

namespace FS1.Game.World
{
    [RequireComponent(typeof(BoxCollider2D))]
    public sealed class FacilityClickHandler : MonoBehaviour
    {
        public static event Action<FacilityId> FacilityClicked;

        private FacilityId facilityId;

        public void Setup(FacilityId id)
        {
            facilityId = id;
        }

        private void OnMouseDown()
        {
            FacilityClicked?.Invoke(facilityId);
        }
    }
}
