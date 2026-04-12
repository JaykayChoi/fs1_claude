using UnityEngine;
using UnityEngine.InputSystem;

namespace FS1.Game.Camera
{
    public sealed class CameraFollow : MonoBehaviour
    {
        [SerializeField]
        private Transform target;

        [SerializeField]
        private float smoothSpeed = 5f;

        [SerializeField]
        private Vector3 offset = new Vector3(0f, 0f, -10f);

        [SerializeField]
        private float minZoom = 3f;

        [SerializeField]
        private float maxZoom = 20f;

        [SerializeField]
        private float zoomSpeed = 64f;

        [SerializeField]
        private float zoomSmoothSpeed = 8f;

        private UnityEngine.Camera cam;
        private float targetZoom;

        private void Awake()
        {
            cam = GetComponent<UnityEngine.Camera>();
            targetZoom = cam.orthographicSize;
            // Y-sort handled via manual sortingOrder on each sprite.
        }

        private void LateUpdate()
        {
            if (target != null)
            {
                var desiredPosition = target.position + offset;
                var smoothed = Vector3.Lerp(
                    transform.position, desiredPosition, smoothSpeed * Time.deltaTime);
                transform.position = smoothed;
            }

            HandleMouseZoom();
            HandlePinchZoom();

            cam.orthographicSize = Mathf.Lerp(
                cam.orthographicSize, targetZoom, zoomSmoothSpeed * Time.deltaTime);
        }

        private void HandleMouseZoom()
        {
            if (Mouse.current == null)
            {
                return;
            }

            if (GameDebug.ConsoleCommand.IsOpen)
            {
                return;
            }

            float scroll = Mouse.current.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f)
            {
                targetZoom -= scroll * zoomSpeed * 0.01f;
                targetZoom = Mathf.Clamp(targetZoom, minZoom, maxZoom);
            }
        }

        private float previousPinchDistance;
        private bool isPinching;

        private void HandlePinchZoom()
        {
            if (Touchscreen.current == null)
            {
                return;
            }

            var touches = Touchscreen.current.touches;
            if (touches.Count < 2)
            {
                isPinching = false;
                return;
            }

            var touch0 = touches[0];
            var touch1 = touches[1];

            if (!touch0.press.isPressed || !touch1.press.isPressed)
            {
                isPinching = false;
                return;
            }

            float currentDistance = Vector2.Distance(
                touch0.position.ReadValue(),
                touch1.position.ReadValue());

            if (!isPinching)
            {
                isPinching = true;
                previousPinchDistance = currentDistance;
                return;
            }

            float delta = currentDistance - previousPinchDistance;
            targetZoom -= delta * zoomSpeed * 0.01f;
            targetZoom = Mathf.Clamp(targetZoom, minZoom, maxZoom);
            previousPinchDistance = currentDistance;
        }
    }
}
