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
        [SerializeField] private float marginFraction = 0.4f;

        [Tooltip("World-space padding (in cells) added to the owned-area bounds for camera-pan clamping.")]
        [SerializeField] private float panMarginCells = 16f;

        private IOwnedAreaService ownedArea;
        private IGridCoordinateService grid;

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
            PushPanBounds(ownedArea.CurrentBounds);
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
            Apply(bounds);
            PushPanBounds(bounds);
        }

        // Pushes the owned-area pan-clamp bounds to CameraFollow. CameraFollow owns the camera
        // transform and applies the actual clamp zoom-awarely each frame (insetting these bounds
        // by the current half-viewport). This binder no longer writes the camera transform — a
        // single owner avoids two LateUpdate writers fighting over the position.
        private void PushPanBounds(BoundsInt b)
        {
            if (cameraFollow == null || grid == null)
            {
                return;
            }

            // Owned-area iso diamond vertices (world-space).
            Vector3 nWorld = grid.CellToCenterWorld(new Vector3Int(b.xMax, b.yMax, 0));
            Vector3 sWorld = grid.CellToCenterWorld(new Vector3Int(b.xMin, b.yMin, 0));
            Vector3 wWorld = grid.CellToCenterWorld(new Vector3Int(b.xMin, b.yMax, 0));
            Vector3 eWorld = grid.CellToCenterWorld(new Vector3Int(b.xMax, b.yMin, 0));

            // Overscroll margin: lets the player pan slightly past the owned-area edge (a
            // margin-wide strip beyond the edge becomes visible) before the clamp stops them.
            float marginX = panMarginCells * 0.5f;
            float marginY = panMarginCells * 0.25f;

            cameraFollow.SetPanBounds(
                wWorld.x - marginX,
                eWorld.x + marginX,
                sWorld.y - marginY,
                nWorld.y + marginY);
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
