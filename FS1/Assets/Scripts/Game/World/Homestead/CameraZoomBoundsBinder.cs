using UnityEngine;
using FS1.Game.Camera;
using VContainer;

// Binds camera max-zoom + camera-position clamp to the currently-owned area.

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Computes a maximum orthographic camera size that keeps the currently-owned
    /// area inside the viewport with a small margin, and updates CameraFollow's
    /// max zoom whenever the owned bounds change. Recomputed dynamically on
    /// expansion so Mari's homestead always fits the screen at full zoom-out.
    /// </summary>
    public sealed class CameraZoomBoundsBinder : MonoBehaviour
    {
        [SerializeField] private CameraFollow cameraFollow;
        [SerializeField] private UnityEngine.Camera sceneCamera;

        [Tooltip("Visible padding around the owned area at max zoom-out, as a fraction of the area's iso half-height.")]
        [Range(0f, 0.5f)]
        [SerializeField] private float marginFraction = 0.1f;

        [Tooltip("World-space padding (in cells) added to the owned-area bounds for camera-pan clamping.")]
        [SerializeField] private float panMarginCells = 5f;

        private IOwnedAreaService ownedArea;
        private IGridCoordinateService grid;
        private BoundsInt currentBounds;

        [Inject]
        public void Construct(IOwnedAreaService ownedArea, IGridCoordinateService grid)
        {
            this.ownedArea = ownedArea;
            this.grid = grid;
        }

        private void Start()
        {
            ownedArea.BoundsChanged += OnBoundsChanged;
            Apply(ownedArea.CurrentBounds);
            SnapCameraToCenter(ownedArea.CurrentBounds);
        }

        private void SnapCameraToCenter(BoundsInt bounds)
        {
            if (cameraFollow == null || grid == null)
            {
                return;
            }

            Vector3Int centerCell = new Vector3Int((bounds.xMin + bounds.xMax) / 2, (bounds.yMin + bounds.yMax) / 2, 0);
            Vector3 worldCenter = grid.CellToCenterWorld(centerCell);
            cameraFollow.SnapTo(worldCenter);
        }

        private void OnDestroy()
        {
            if (ownedArea != null)
            {
                ownedArea.BoundsChanged -= OnBoundsChanged;
            }
        }

        private void OnBoundsChanged(BoundsInt bounds)
        {
            currentBounds = bounds;
            Apply(bounds);
        }

        private void LateUpdate()
        {
            ClampCameraPosition();
        }

        private void ClampCameraPosition()
        {
            UnityEngine.Camera cam = sceneCamera != null ? sceneCamera : UnityEngine.Camera.main;
            if (cam == null || grid == null || ownedArea == null)
            {
                return;
            }

            BoundsInt b = ownedArea.CurrentBounds;
            // Owned-area iso diamond vertices (world-space).
            Vector3 nWorld = grid.CellToCenterWorld(new Vector3Int(b.xMax, b.yMax, 0));
            Vector3 sWorld = grid.CellToCenterWorld(new Vector3Int(b.xMin, b.yMin, 0));
            Vector3 wWorld = grid.CellToCenterWorld(new Vector3Int(b.xMin, b.yMax, 0));
            Vector3 eWorld = grid.CellToCenterWorld(new Vector3Int(b.xMax, b.yMin, 0));

            float marginX = panMarginCells * 0.5f;
            float marginY = panMarginCells * 0.25f;
            float xMin = wWorld.x - marginX;
            float xMax = eWorld.x + marginX;
            float yMin = sWorld.y - marginY;
            float yMax = nWorld.y + marginY;

            Vector3 p = cam.transform.position;
            p.x = Mathf.Clamp(p.x, xMin, xMax);
            p.y = Mathf.Clamp(p.y, yMin, yMax);
            cam.transform.position = p;
        }

        private void Apply(BoundsInt bounds)
        {
            UnityEngine.Camera cam = sceneCamera != null ? sceneCamera : UnityEngine.Camera.main;
            if (cam == null || grid == null)
            {
                return;
            }

            // Iso diamond corners: N=(xMax,yMax) top, S=(xMin,yMin) bottom,
            // W=(xMin,yMax) leftmost, E=(xMax,yMin) rightmost.
            Vector3 nWorld = grid.CellToCenterWorld(new Vector3Int(bounds.xMax, bounds.yMax, 0));
            Vector3 sWorld = grid.CellToCenterWorld(new Vector3Int(bounds.xMin, bounds.yMin, 0));
            Vector3 wWorld = grid.CellToCenterWorld(new Vector3Int(bounds.xMin, bounds.yMax, 0));
            Vector3 eWorld = grid.CellToCenterWorld(new Vector3Int(bounds.xMax, bounds.yMin, 0));

            float halfHeight = (nWorld.y - sWorld.y) * 0.5f;
            float halfWidth = (eWorld.x - wWorld.x) * 0.5f;

            float requiredHeight = halfHeight * (1f + marginFraction);
            float requiredWidthAsHeight = halfWidth * (1f + marginFraction) / Mathf.Max(cam.aspect, 0.0001f);

            float maxOrthoSize = Mathf.Max(requiredHeight, requiredWidthAsHeight);

            if (cameraFollow != null)
            {
                SetCameraFollowMaxZoom(cameraFollow, maxOrthoSize);
            }
            else
            {
                cam.orthographicSize = Mathf.Min(cam.orthographicSize, maxOrthoSize);
            }
        }

        private static void SetCameraFollowMaxZoom(CameraFollow cameraFollow, float value)
        {
            // CameraFollow stores a private serialized field 'maxZoom'. Use reflection
            // so this binder doesn't require an API change on CameraFollow.
            var t = cameraFollow.GetType();
            var f = t.GetField("maxZoom",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (f != null && f.FieldType == typeof(float))
            {
                f.SetValue(cameraFollow, value);
            }
        }
    }
}
