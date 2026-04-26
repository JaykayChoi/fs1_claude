using System;
using FS1.Cms;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace FS1.Game.World
{
    [RequireComponent(typeof(BoxCollider2D))]
    public sealed class FacilityClickHandler : MonoBehaviour
    {
        public static event Action<FacilityId> FacilityClicked;

        private FacilityId facilityId;
        private BoxCollider2D col;

        private void Awake()
        {
            col = GetComponent<BoxCollider2D>();
        }

        public void Setup(FacilityId id)
        {
            facilityId = id;
        }

        private void Update()
        {
            if (!Mouse.current.leftButton.wasPressedThisFrame)
            {
                return;
            }

            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                return;
            }

            Vector2 worldPos = UnityEngine.Camera.main.ScreenToWorldPoint(Mouse.current.position.ReadValue());
            if (!col.OverlapPoint(worldPos))
            {
                return;
            }

            FacilityClicked?.Invoke(facilityId);
        }
    }
}
