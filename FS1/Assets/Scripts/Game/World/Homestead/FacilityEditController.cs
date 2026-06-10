using System.Linq;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core;
using FS1.Core.Toast;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Clients;
using FS1.Backend;
using FS1.Views.World;
using FS1.Game.DebugTools;
using UnityEngine;
using VContainer;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    public sealed class FacilityEditController : MonoBehaviour
    {
        [SerializeField]
        private ConsoleCommandGridOverlay gridOverlay;

        [SerializeField]
        private FacilityEditTileOverlay tileOverlay;

        [SerializeField]
        private FacilityEditActionBar actionBar;

        private IReadOnlyFacilityEditState editState;
        private IFacilityEditService editService;
        private IFacilityStore facilityStore;
        private FacilitySpawner facilitySpawner;
        private TilemapBuilder tilemapBuilder;
        private PassabilityManager passability;
        private NetworkEventBus eventBus;
        private IFacilityBackend facilityBackend;

        private Grid grid;
        private GameObject currentFacilityGo;
        private FacilityId editingFacilityId;
        private int currentTileX;
        private int currentTileY;
        private int currentWidth;
        private int currentHeight;
        private int originalTileX;
        private int originalTileY;
        private EFacilityState originalState;
        private int currentDirection;
        private int originalDirection;
        private bool dragOffsetInitialized;
        private Vector3Int dragCellOffset;
        private bool isProcessingButton;

        [Inject]
        public void Construct(
            IReadOnlyFacilityEditState editState,
            IFacilityEditService editService,
            IFacilityStore facilityStore,
            FacilitySpawner facilitySpawner,
            TilemapBuilder tilemapBuilder,
            PassabilityManager passability,
            NetworkEventBus eventBus, IFacilityBackend facilityBackend)
        {
            this.editState = editState;
            this.editService = editService;
            this.facilityStore = facilityStore;
            this.facilitySpawner = facilitySpawner;
            this.tilemapBuilder = tilemapBuilder;
            this.passability = passability;
            this.eventBus = eventBus;
            this.facilityBackend = facilityBackend;
        }

        private void Start()
        {
            grid = tilemapBuilder != null ? tilemapBuilder.Grid : null;
            editState.IsEditing.ValueChanged += OnEditingChanged;

            if (actionBar != null)
            {
                actionBar.OnBackClicked = HandleBackClicked;
                actionBar.OnOkClicked = () => _ = HandleOkClickedAsync();
                actionBar.OnKeepClicked = () => _ = HandleKeepClickedAsync();
                actionBar.OnRotationClicked = HandleRotationClicked;
            }
        }

        private void OnEnable()
        {
            FacilityClickHandler.FacilityLongPressed += OnFacilityEnterEdit;
            FacilityClickHandler.FacilityInventoryPlacementRequested += OnFacilityEnterEdit;
            FacilityClickHandler.FacilityDragMoved += OnFacilityDragMoved;
        }

        private void OnDisable()
        {
            FacilityClickHandler.FacilityLongPressed -= OnFacilityEnterEdit;
            FacilityClickHandler.FacilityInventoryPlacementRequested -= OnFacilityEnterEdit;
            FacilityClickHandler.FacilityDragMoved -= OnFacilityDragMoved;
        }

        private void OnDestroy()
        {
            if (editState != null)
            {
                editState.IsEditing.ValueChanged -= OnEditingChanged;
            }
        }

        private void OnFacilityEnterEdit(FacilityId facilityId)
        {
            editService.Enter(facilityId);
        }

        private void OnEditingChanged(bool isEditing)
        {
            if (isEditing)
            {
                EnterEditMode(editState.EditingFacilityId.Value);
            }
            else
            {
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

            editingFacilityId = facilityId;
            originalState = facility.State;
            currentDirection = facility.Direction;
            originalDirection = facility.Direction;
            currentWidth = cmsRow.Width;
            currentHeight = cmsRow.Height;

            if (facility.State == EFacilityState.Inventory)
            {
                Vector3Int centerCell = grid != null
                    ? grid.WorldToCell(UnityEngine.Camera.main.transform.position)
                    : Vector3Int.zero;
                // Spawn at the nearest CONFIRMABLE spot, not the raw camera-center cell: the
                // naive center can overlap the house/perimeter blockers, leaving the preview
                // unconfirmable (the OK pre-check toasts) with no obvious recovery — worst
                // during the MQ1 guided build, where most input is locked.
                Vector3Int anchor = FindNearestPlaceableAnchor(
                    centerCell, cmsRow.Width, cmsRow.Height);
                currentFacilityGo = facilitySpawner.SpawnInventoryFacility(
                    facilityId, facility.No, anchor.x, anchor.y);
                if (currentFacilityGo == null)
                {
                    editService.Exit();
                    return;
                }
                currentTileX = anchor.x;
                currentTileY = anchor.y;
                originalTileX = anchor.x;
                originalTileY = anchor.y;
            }
            else
            {
                if (!facilitySpawner.TryGetFacilityObject(facilityId, out currentFacilityGo))
                {
                    Debug.LogWarning($"[FacilityEditController] No GameObject found for facility {facilityId}.");
                    editService.Exit();
                    return;
                }
                currentTileX = facility.PosX;
                currentTileY = facility.PosY;
                originalTileX = facility.PosX;
                originalTileY = facility.PosY;
                UnblockCurrentTiles();
            }

            var facilityRenderer = currentFacilityGo.GetComponent<SpriteRenderer>();
            int facilitySortingOrder = facilityRenderer != null ? facilityRenderer.sortingOrder : 0;

            // Reflect the facility's stored orientation on entry. For a placed facility
            // the spawner already applied flipX, but re-applying here keeps inventory
            // placements (always direction 0) and edit state consistent.
            ApplyDirectionFlip(currentFacilityGo, currentDirection);

            dragOffsetInitialized = false;

            SetFacilityAlpha(currentFacilityGo, 0.8f);

            ShowGridOverlay();

            if (tileOverlay != null && grid != null)
            {
                tileOverlay.Show(
                    currentTileX, currentTileY, currentWidth, currentHeight,
                    grid, facilitySortingOrder);
            }

            // The edit circle is the WORLD drag region (grab the facility to move it). It still
            // follows the facility even though the action buttons are now a fixed screen bar.
            (Vector3 center, float radius) = GetCircleParams(currentFacilityGo);
            editService.SetEditCircle(new Vector2(center.x, center.y), radius);

            if (actionBar != null)
            {
                actionBar.Show();
                // Grey out / disable Keep for facilities that cannot be stored.
                actionBar.SetKeepInteractable(cmsRow.IsKeepable);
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

            if (actionBar != null)
            {
                actionBar.Hide();
            }

            SetFacilityAlpha(currentFacilityGo, 1f);
            currentFacilityGo = null;
            currentWidth = 0;
            currentHeight = 0;
        }

        private void HandleBackClicked()
        {
            if (isProcessingButton)
            {
                return;
            }

            bool wasInventory = originalState == EFacilityState.Inventory;
            FacilityId despawnId = editingFacilityId;

            if (wasInventory)
            {
                currentWidth = 0;
                currentHeight = 0;
            }

            RevertVisualToOriginal();
            editService.Exit();

            if (wasInventory)
            {
                facilitySpawner.Despawn(despawnId);
            }
        }

        private async UniTask HandleOkClickedAsync()
        {
            if (isProcessingButton)
            {
                return;
            }

            bool positionChanged = currentTileX != originalTileX || currentTileY != originalTileY;
            bool directionChanged = currentDirection != originalDirection;
            bool stateChanged = originalState == EFacilityState.Inventory;

            if (!positionChanged && !directionChanged && !stateChanged)
            {
                editService.Exit();
                return;
            }

            // Pre-flight passability check: if any footprint cell is blocked, abort
            // and toast the player. The red-tile overlay (FacilityEditTileOverlay) already
            // shows this visually, but the server would otherwise reject silently with the
            // generic "이동에 실패했습니다." toast — a placement-specific message is clearer.
            if (HasBlockedFootprintCell())
            {
                ToastMsg.Show(CmsLocalization.Get("CommonUI", "Loc_CannotPlace", "배치할 수 없습니다"));
                return;
            }

            isProcessingButton = true;
            var response = await facilityBackend.MoveAsync(
                editingFacilityId, currentTileX, currentTileY, currentDirection);
            isProcessingButton = false;

            if (response.IsSuccess)
            {
                editService.Exit();
            }
            else
            {
                RevertVisualToOriginal();
                ToastMsg.Show("이동에 실패했습니다.");
            }
        }

        private async UniTask HandleKeepClickedAsync()
        {
            if (isProcessingButton)
            {
                return;
            }

            // An Inventory-state facility (just bought from the tray, or taken out of
            // storage for placement) is ALREADY in the server-side inventory — buy
            // stores it as FacilityStateInventory, and the server keep endpoint rejects
            // any non-Placed facility with CodeInvalidState. Sending keep here would
            // always fail, so treat Keep as a local cancel identical to the X button.
            if (originalState == EFacilityState.Inventory)
            {
                HandleBackClicked();
                return;
            }

            isProcessingButton = true;
            var response = await facilityBackend.KeepAsync(editingFacilityId);
            isProcessingButton = false;

            if (response.IsSuccess)
            {
                facilitySpawner.Despawn(editingFacilityId);
                currentWidth = 0;
                currentHeight = 0;
                editService.Exit();
            }
            else
            {
                ToastMsg.Show("보관에 실패했습니다.");
            }
        }

        private void HandleRotationClicked()
        {
            if (isProcessingButton)
            {
                return;
            }

            // direction is a 0/1 orientation toggle. Flip locally for instant visual
            // feedback; it is persisted on OK via facility/move (carried as the new
            // direction field) and reverted on Back. A pure rotation with no move still
            // persists because HandleOkClickedAsync counts directionChanged as a change.
            currentDirection = currentDirection == 0 ? 1 : 0;
            ApplyDirectionFlip(currentFacilityGo, currentDirection);
        }

        private void RevertVisualToOriginal()
        {
            currentTileX = originalTileX;
            currentTileY = originalTileY;
            currentDirection = originalDirection;
            ApplyDirectionFlip(currentFacilityGo, currentDirection);
            if (currentFacilityGo != null && grid != null)
            {
                currentFacilityGo.transform.position = grid.CellToWorld(
                    new Vector3Int(originalTileX, originalTileY, 0));
            }
            if (tileOverlay != null && grid != null)
            {
                tileOverlay.UpdatePosition(originalTileX, originalTileY, currentWidth, currentHeight, grid);
            }
        }

        // Nearest fully-passable width×height anchor to `center`, searched in expanding
        // square rings (perimeter cells only, so each radius is visited once). Uses the SAME
        // passability predicate as the OK pre-check (HasBlockedFootprintCell), so a returned
        // anchor is always immediately confirmable; ownership is still the server's call on
        // OK, exactly as before. Falls back to `center` when nothing free exists within the
        // search radius — the OK pre-check then refuses, same as the pre-search behavior.
        private Vector3Int FindNearestPlaceableAnchor(Vector3Int center, int width, int height)
        {
            const int MaxRings = 12;
            if (passability == null)
            {
                return center;
            }
            for (int r = 0; r <= MaxRings; r++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r)
                        {
                            continue;
                        }
                        var anchor = new Vector3Int(center.x + dx, center.y + dy, 0);
                        if (IsFootprintPlaceable(anchor, width, height))
                        {
                            return anchor;
                        }
                    }
                }
            }
            return center;
        }

        private bool IsFootprintPlaceable(Vector3Int anchor, int width, int height)
        {
            for (int dx = 0; dx < width; dx++)
            {
                for (int dy = 0; dy < height; dy++)
                {
                    if (!passability.IsPassable(new Vector3Int(anchor.x + dx, anchor.y + dy, 0)))
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        // Returns true if any cell in the current footprint is non-passable.
        // Mirrors the per-cell check FacilityEditTileOverlay uses for its red overlay,
        // so visual feedback and OK-button validation always agree.
        private bool HasBlockedFootprintCell()
        {
            if (passability == null || currentWidth <= 0 || currentHeight <= 0)
            {
                return false;
            }
            for (int dx = 0; dx < currentWidth; dx++)
            {
                for (int dy = 0; dy < currentHeight; dy++)
                {
                    var cell = new Vector3Int(currentTileX + dx, currentTileY + dy, 0);
                    if (!passability.IsPassable(cell))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private void ReblockCurrentTiles()
        {
            if (passability == null || currentWidth <= 0 || currentHeight <= 0)
            {
                return;
            }
            passability.Block(new BoundsInt(
                currentTileX, currentTileY, 0, currentWidth, currentHeight, 1));
        }

        private void UnblockCurrentTiles()
        {
            if (passability == null || currentWidth <= 0 || currentHeight <= 0)
            {
                return;
            }
            passability.Unblock(new BoundsInt(
                currentTileX, currentTileY, 0, currentWidth, currentHeight, 1));
        }

        private void OnFacilityDragMoved(Vector3Int cellPos)
        {
            if (currentFacilityGo == null || grid == null)
            {
                return;
            }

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

            // QV facility position convention: footprint bottom vertex at anchor cell.
            currentFacilityGo.transform.position = grid.CellToWorld(targetCell);

            if (tileOverlay != null)
            {
                tileOverlay.UpdatePosition(
                    currentTileX, currentTileY, currentWidth, currentHeight, grid);
            }

            // Keep the world drag region centered on the facility as it moves. The action
            // bar is screen-fixed, so it does not follow the facility anymore.
            var sr = currentFacilityGo.GetComponent<SpriteRenderer>();
            Vector3 center = sr != null && sr.bounds.size != Vector3.zero
                ? sr.bounds.center
                : GetFacilityCenter(currentFacilityGo);
            editService.SetEditCircleCenter(new Vector2(center.x, center.y));
        }

        private Vector3 GetFacilityCenter(GameObject facilityGo)
        {
            return facilityGo.transform.position
                + new Vector3(0f, currentHeight * grid.cellSize.y * 0.5f, 0f);
        }

        private (Vector3 center, float radius) GetCircleParams(GameObject facilityGo)
        {
            var sr = facilityGo.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                if (sr.bounds.size == Vector3.zero)
                {
                    var anim = facilityGo.GetComponent<Animator>();
                    if (anim != null)
                    {
                        anim.Update(0f);
                    }
                }

                if (sr.bounds.size != Vector3.zero)
                {
                    Bounds b = sr.bounds;
                    float radius = Mathf.Max(b.extents.x, b.extents.y) + grid.cellSize.x * 1.8f;
                    return (b.center, radius);
                }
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

            // The chimney smoke child has its own SpriteRenderer that must dim with
            // the building (it stays visible — not hidden — so the in-edit rotation
            // mirror remains observable). Resolved by component type, NOT by switching
            // the root lookup above to GetComponentInChildren: that is self-inclusive
            // and would keep returning the root SR while silently skipping the child.
            var smoke = facilityGo.GetComponentInChildren<FacilitySmoke>();
            if (smoke != null)
            {
                smoke.SetAlpha(alpha);
            }
        }

        // Maps the 0/1 orientation flag to the facility sprite's horizontal flip.
        // direction 0 = default (no flip), 1 = flipped (flipX). The sprite pivot is
        // bottom-center (0.5, 0), so flipX mirrors around the foot anchor's x and
        // leaves the footprint position unchanged.
        private static void ApplyDirectionFlip(GameObject facilityGo, int direction)
        {
            if (facilityGo == null)
            {
                return;
            }

            var sr = facilityGo.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                sr.flipX = direction == 1;
            }

            // flipX mirrors only the root's own sprite — the chimney smoke child's
            // transform does not move with it. Re-anchor the smoke from its stored
            // base offset (sign-aware: some chimneys sit left of center) so the
            // rotation toggle visibly moves the dimmed smoke during the session.
            var smoke = facilityGo.GetComponentInChildren<FacilitySmoke>();
            if (smoke != null)
            {
                smoke.ApplyDirection(direction);
            }
        }

        private void ShowGridOverlay()
        {
            if (gridOverlay == null || grid == null)
            {
                return;
            }
            gridOverlay.Draw(grid, 20, new Vector3Int(currentTileX, currentTileY, 0));
        }
    }
}
