using FS1.Core.Config;
using FS1.Game.World;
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

        [SerializeField]
        private GameConfig gameConfig;

        [SerializeField]
        private float dragPanSpeed = 0.01f;

        [SerializeField]
        private float defaultZoom = 6f;

        private UnityEngine.Camera cam;
        private float targetZoom;
        private Vector2 dragPanOrigin;
        private bool isDragPanning;
        private bool userHasPanned;
        private float previousPinchDistance;
        private bool isPinching;

        public bool ForceDragPan { get; set; }

        private void Awake()
        {
            cam = GetComponent<UnityEngine.Camera>();
            targetZoom = defaultZoom;
            cam.orthographicSize = defaultZoom;
            // Y-sort handled via manual sortingOrder on each sprite.
        }

        private void LateUpdate()
        {
            HandleDragPan();

            if (!isDragPanning && !userHasPanned && target != null)
            {
                bool autoFollow = gameConfig == null
                    || gameConfig.controlMode == ControlMode.Manual;
                if (autoFollow && !ForceDragPan)
                {
                    var desiredPosition = target.position + offset;
                    var smoothed = Vector3.Lerp(
                        transform.position, desiredPosition, smoothSpeed * Time.deltaTime);
                    smoothed = SnapToPixelGrid(smoothed);
                    transform.position = smoothed;
                }
            }

            HandleMouseZoom();
            HandlePinchZoom();

            cam.orthographicSize = Mathf.Lerp(
                cam.orthographicSize, targetZoom, zoomSmoothSpeed * Time.deltaTime);
        }

        public void RecenterOnTarget()
        {
            userHasPanned = false;
        }

        public void SnapTo(Vector3 worldPos)
        {
            transform.position = new Vector3(worldPos.x, worldPos.y, transform.position.z);
            userHasPanned = true;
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

        private Vector3 SnapToPixelGrid(Vector3 position)
        {
            float unitsPerPixel = 2f * cam.orthographicSize / cam.pixelHeight;
            position.x = Mathf.Round(position.x / unitsPerPixel) * unitsPerPixel;
            position.y = Mathf.Round(position.y / unitsPerPixel) * unitsPerPixel;
            return position;
        }

        private void HandleDragPan()
        {
            if (FacilityClickHandler.IsDraggingFacility)
            {
                isDragPanning = false;
                return;
            }

            // 마우스 드래그 패닝
            if (Mouse.current != null)
            {
                if (Mouse.current.leftButton.wasPressedThisFrame
                    && !FacilityClickHandler.IsPointerDownOnBuildCatalog)
                {
                    dragPanOrigin = Mouse.current.position.ReadValue();
                    isDragPanning = true;
                }

                if (isDragPanning && Mouse.current.leftButton.isPressed)
                {
                    Vector2 current = Mouse.current.position.ReadValue();
                    Vector2 delta = current - dragPanOrigin;
                    if (delta.sqrMagnitude > 0.5f)
                    {
                        transform.position -= (Vector3)(delta * dragPanSpeed);
                        dragPanOrigin = current;
                        userHasPanned = true;
                    }
                }

                if (Mouse.current.leftButton.wasReleasedThisFrame)
                {
                    isDragPanning = false;
                }
            }

            // 터치 단일 핑거 드래그 (2핑거는 핀치줌에 사용 중)
            if (Touchscreen.current != null && Touchscreen.current.touches.Count == 1)
            {
                var touch = Touchscreen.current.touches[0];
                var phase = touch.phase.ReadValue();

                if (phase == UnityEngine.InputSystem.TouchPhase.Began
                    && !FacilityClickHandler.IsPointerDownOnBuildCatalog)
                {
                    dragPanOrigin = touch.position.ReadValue();
                    isDragPanning = true;
                }
                else if (isDragPanning && phase == UnityEngine.InputSystem.TouchPhase.Moved)
                {
                    Vector2 current = touch.position.ReadValue();
                    Vector2 delta = current - dragPanOrigin;
                    transform.position -= (Vector3)(delta * dragPanSpeed);
                    dragPanOrigin = current;
                }
                else if (phase == UnityEngine.InputSystem.TouchPhase.Ended
                    || phase == UnityEngine.InputSystem.TouchPhase.Canceled)
                {
                    isDragPanning = false;
                }
            }
        }
    }
}
