using System.Linq;
using FS1.Cms;
using FS1.Models;
using FS1.Models.Application;
using FS1.Views.World;
using GameDebug;
using UnityEngine;
using VContainer;

namespace FS1.Game.World
{
    public sealed class FacilityEditController : MonoBehaviour
    {
        [SerializeField]
        private ConsoleCommandGridOverlay gridOverlay;

        [SerializeField]
        private FacilityEditTileOverlay tileOverlay;

        [SerializeField]
        private FacilityEditCircularUI circularUI;

        private IReadOnlyFacilityEditState editState;
        private IFacilityEditService editService;
        private IFacilityStore facilityStore;
        private FacilitySpawner facilitySpawner;
        private IReadOnlyBuildCatalogState buildCatalogState;

        private Grid grid;
        private GameObject currentFacilityGo;
        private int currentTileX;
        private int currentTileY;
        private int currentWidth;
        private int currentHeight;
        private bool dragOffsetInitialized;
        private Vector3Int dragCellOffset;

        [Inject]
        public void Construct(
            IReadOnlyFacilityEditState editState,
            IFacilityEditService editService,
            IFacilityStore facilityStore,
            FacilitySpawner facilitySpawner,
            IReadOnlyBuildCatalogState buildCatalogState)
        {
            this.editState = editState;
            this.editService = editService;
            this.facilityStore = facilityStore;
            this.facilitySpawner = facilitySpawner;
            this.buildCatalogState = buildCatalogState;
        }

        private void Start()
        {
            grid = PassabilityManager.FindMainGameGrid();
            editState.IsEditing.ValueChanged += OnEditingChanged;
            buildCatalogState.IsOpen.ValueChanged += OnBuildCatalogOpenChanged;
            FacilityClickHandler.IsBuildCatalogOpen = buildCatalogState.IsOpen.Value;

            if (circularUI != null)
            {
                circularUI.OnAnyButtonClicked = () => editService.Exit();
            }
        }

        private void OnEnable()
        {
            FacilityClickHandler.FacilityLongPressed += OnFacilityLongPressed;
            FacilityClickHandler.FacilityDragMoved += OnFacilityDragMoved;
        }

        private void OnDisable()
        {
            FacilityClickHandler.FacilityLongPressed -= OnFacilityLongPressed;
            FacilityClickHandler.FacilityDragMoved -= OnFacilityDragMoved;
        }

        private void OnDestroy()
        {
            if (editState != null)
            {
                editState.IsEditing.ValueChanged -= OnEditingChanged;
            }
            if (buildCatalogState != null)
            {
                buildCatalogState.IsOpen.ValueChanged -= OnBuildCatalogOpenChanged;
            }
        }

        private void OnBuildCatalogOpenChanged(bool isOpen)
        {
            FacilityClickHandler.IsBuildCatalogOpen = isOpen;
        }

        private void OnFacilityLongPressed(FacilityId facilityId)
        {
            editService.Enter(facilityId);
        }

        private void OnEditingChanged(bool isEditing)
        {
            FacilityClickHandler.IsEditModeActive = isEditing;

            if (isEditing)
            {
                FacilityClickHandler.EditingFacilityId = editState.EditingFacilityId.Value;
                EnterEditMode(editState.EditingFacilityId.Value);
            }
            else
            {
                FacilityClickHandler.EditingFacilityId = default;
                ExitEditMode();
            }
        }

        private void EnterEditMode(FacilityId facilityId)
        {
            var facility = facilityStore.Facilities.FirstOrDefault(f => f.Id.Equals(facilityId));
            if (facility == null)
            {
                Debug.LogWarning($"[FacilityEditController] Facility {facilityId} not found in store.");
                editService.Exit();
                return;
            }

            CmsFacilityRow cmsRow = CmsManager.GetFacility(facility.No);
            if (cmsRow == null || cmsRow.IsInvalid())
            {
                Debug.LogWarning($"[FacilityEditController] CMS row not found for FacilityNo {facility.No}.");
                editService.Exit();
                return;
            }

            if (!facilitySpawner.TryGetFacilityObject(facilityId, out currentFacilityGo))
            {
                Debug.LogWarning($"[FacilityEditController] No GameObject found for facility {facilityId}.");
                editService.Exit();
                return;
            }

            currentTileX = facility.PosX;
            currentTileY = facility.PosY;
            currentWidth = cmsRow.Width;
            currentHeight = cmsRow.Height;

            // Temporarily unblock this facility's tiles so passability checks
            // on the overlay reflect underlying terrain, not the facility itself.
            UnblockCurrentTiles();

            var facilityRenderer = currentFacilityGo.GetComponent<SpriteRenderer>();
            int facilitySortingOrder = facilityRenderer != null ? facilityRenderer.sortingOrder : 0;

            dragOffsetInitialized = false;

            SetFacilityAlpha(currentFacilityGo, 0.8f);  // 투명도 조절

            ShowGridOverlay();

            if (tileOverlay != null && grid != null)
            {
                tileOverlay.Show(currentTileX, currentTileY, currentWidth, currentHeight, grid, facilitySortingOrder);
            }

            (Vector3 center, float radius) = GetCircleParams(currentFacilityGo);
            FacilityClickHandler.EditCircleCenter = new Vector2(center.x, center.y);
            FacilityClickHandler.EditCircleRadius = radius;

            if (circularUI != null)
            {
                circularUI.Show(center, radius, facilitySortingOrder + 1);
            }
        }

        private void ExitEditMode()
        {
            ReblockCurrentTiles();

            if (gridOverlay != null)
            {
                gridOverlay.Destroy();
            }

            if (tileOverlay != null)
            {
                tileOverlay.Hide();
            }

            if (circularUI != null)
            {
                circularUI.Hide();
            }

            SetFacilityAlpha(currentFacilityGo, 1f);
            currentFacilityGo = null;
            currentWidth = 0;
            currentHeight = 0;
        }

        private void ReblockCurrentTiles()
        {
            if (PassabilityManager.Instance == null || currentWidth <= 0 || currentHeight <= 0)
            {
                return;
            }

            for (int dx = 0; dx < currentWidth; dx++)
            {
                for (int dy = 0; dy < currentHeight; dy++)
                {
                    PassabilityManager.Instance.SetBlocked(currentTileX + dx, currentTileY + dy, "facility");
                }
            }
        }

        private void OnFacilityDragMoved(Vector3Int cellPos)
        {
            if (currentFacilityGo == null || grid == null)
            {
                return;
            }

            // On the first drag event, record the offset between the mouse cell and
            // the facility origin so the facility doesn't jump to the click position.
            if (!dragOffsetInitialized)
            {
                dragCellOffset = new Vector3Int(
                    cellPos.x - currentTileX,
                    cellPos.y - currentTileY,
                    0);
                dragOffsetInitialized = true;
            }

            Vector3Int targetCell = cellPos - dragCellOffset;
            currentTileX = targetCell.x;
            currentTileY = targetCell.y;

            // Match FacilitySpawner's world-position formula.
            Vector3 worldPos = grid.CellToWorld(targetCell);
            worldPos.x += currentWidth * grid.cellSize.x * 0.5f;
            currentFacilityGo.transform.position = worldPos;

            if (tileOverlay != null)
            {
                tileOverlay.UpdatePosition(currentTileX, currentTileY, currentWidth, currentHeight, grid);
            }

            var sr = currentFacilityGo.GetComponent<SpriteRenderer>();
            Vector3 center = sr != null && sr.bounds.size != Vector3.zero
                ? sr.bounds.center
                : GetFacilityCenter(currentFacilityGo);
            FacilityClickHandler.EditCircleCenter = new Vector2(center.x, center.y);

            if (circularUI != null)
            {
                circularUI.FollowPosition(center);
            }
        }

        private Vector3 GetFacilityCenter(GameObject facilityGo)
        {
            return facilityGo.transform.position
                + new Vector3(0f, currentHeight * grid.cellSize.y * 0.5f, 0f);
        }

        private (Vector3 center, float radius) GetCircleParams(GameObject facilityGo)
        {
            var sr = facilityGo.GetComponent<SpriteRenderer>();
            if (sr != null && sr.bounds.size != Vector3.zero)
            {
                Bounds b = sr.bounds;
                float radius = Mathf.Max(b.extents.x, b.extents.y) + grid.cellSize.x * 1.8f;    // 원 크기 조절
                return (b.center, radius);
            }

            float fallbackRadius = (Mathf.Max(currentWidth, currentHeight) + 1) * grid.cellSize.x * 0.5f;
            return (GetFacilityCenter(facilityGo), fallbackRadius);
        }

        private static void SetFacilityAlpha(GameObject facilityGo, float alpha)
        {
            if (facilityGo == null)
            {
                return;
            }

            var sr = facilityGo.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                var c = sr.color;
                c.a = alpha;
                sr.color = c;
            }
        }

        private void UnblockCurrentTiles()
        {
            if (PassabilityManager.Instance == null)
            {
                return;
            }

            for (int dx = 0; dx < currentWidth; dx++)
            {
                for (int dy = 0; dy < currentHeight; dy++)
                {
                    PassabilityManager.Instance.SetPassable(currentTileX + dx, currentTileY + dy);
                }
            }
        }

        private void ShowGridOverlay()
        {
            if (gridOverlay == null)
            {
                return;
            }

            IslandTilemapBuilder builder = FindAnyObjectByType<IslandTilemapBuilder>();
            if (builder == null)
            {
                Debug.LogWarning("[FacilityEditController] IslandTilemapBuilder not found.");
                return;
            }

            System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;

            var wField = builder.GetType().GetField("islandWidth", flags);
            var hField = builder.GetType().GetField("islandHeight", flags);

            if (wField == null || hField == null)
            {
                Debug.LogWarning("[FacilityEditController] IslandTilemapBuilder width/height fields not found.");
                return;
            }

            int mapW = (int)wField.GetValue(builder);
            int mapH = (int)hField.GetValue(builder);
            gridOverlay.Draw(mapW, mapH, mapW / 2f, mapH / 2f, grid);
        }
    }
}
