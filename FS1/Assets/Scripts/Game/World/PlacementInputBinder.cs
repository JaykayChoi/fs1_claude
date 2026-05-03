using UnityEngine;
using UnityEngine.InputSystem;
using FS1.Core.Toast;
using FS1.Models.Application;
using VContainer;

namespace FS1.Game.World
{
    /// <summary>
    /// Scene Binder that drives BuildPlacementService from mouse input. Casts
    /// each frame's mouse position through the camera onto the iso XY plane
    /// (Plane normal = Vector3.forward), feeds the world point to UpdateHover,
    /// and confirms / cancels on click / Esc.
    /// </summary>
    public sealed class PlacementInputBinder : MonoBehaviour
    {
        [SerializeField] private UnityEngine.Camera sceneCamera;

        private IBuildPlacementService placementService;
        private IReadOnlyBuildPlacementState placementState;
        private Plane groundPlane;

        [Inject]
        public void Construct(
            IBuildPlacementService placementService,
            IReadOnlyBuildPlacementState placementState)
        {
            this.placementService = placementService;
            this.placementState = placementState;
        }

        private void Awake()
        {
            // Unity 2D Isometric grid lies on the XY plane (forward = +Z).
            groundPlane = new Plane(Vector3.forward, Vector3.zero);
        }

        private void Update()
        {
            if (placementState == null || !placementState.IsPlacing.Value)
            {
                return;
            }

            if (Mouse.current == null)
            {
                return;
            }

            UnityEngine.Camera cam = sceneCamera != null ? sceneCamera : UnityEngine.Camera.main;
            if (cam == null)
            {
                return;
            }

            Vector2 screenPos = Mouse.current.position.ReadValue();
            Ray ray = cam.ScreenPointToRay(screenPos);
            if (groundPlane.Raycast(ray, out float enter))
            {
                Vector3 worldPoint = ray.GetPoint(enter);
                placementService.UpdateHover(worldPoint);
            }

            if (Mouse.current.leftButton.wasPressedThisFrame)
            {
                bool isValid = placementState.IsPlacementValid.Value;
                bool placed = placementService.TryConfirm();
                if (!placed && !isValid)
                {
                    ToastMsg.Show("Cannot place here");
                }
            }

            if (Mouse.current.rightButton.wasPressedThisFrame
                || (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame))
            {
                placementService.Cancel();
            }
        }
    }
}
