using System.Linq;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core;
using FS1.Core.Toast;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;
using FS1.Views.World;
using UnityEngine;
using VContainer;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    public sealed class FacilityEditController : MonoBehaviour
    {
        // Reserved temp id for a pending-purchase preview facility. The buy-category tray click
        // opens edit mode BEFORE facility/buy, so the previewed facility has no server record and
        // no real FacilityId yet — this sentinel keys the local FacilitySpawner preview until the
        // awaited BuyPlaceAsync response carries the real minted id. INVARIANT: the sentinel must
        // NEVER enter FacilityStore (the Store is a pure server-state cache fed only by the real
        // FacilityBuy L2C event; a sentinel row would be a phantom facility). ulong.MaxValue is
        // safe because real ids are small, server-minted, monotonically increasing values that
        // never reach it. Public so the guided-build tutorial step (MqPlaceFacilityPresentationStep)
        // can recognize a pending-purchase edit by id (the editing facility is absent from the
        // Store, so it cannot be matched by FacilityNo there).
        public static readonly FacilityId PendingPurchaseSentinelId =
            new FacilityId(ulong.MaxValue);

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
        private ICmsProvider cms;
        // Read-only friend-visit state (project-scoped). While visiting a friend's homestead the
        // facility edit flow must never start — see the enter-mode guards.
        private IReadOnlyFriendVisitState friendVisitState;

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

        // Pending-purchase context: the current edit session was opened by a buy-category tray
        // click and nothing is bought yet. While set, OK calls BuyPlaceAsync and Keep calls
        // BuyKeepAsync (deferred facility/buy) instead of the move/keep endpoints, and Back
        // despawns the sentinel preview without any API call. pendingPurchaseNo is the chosen
        // FacilityNo to buy on confirm. Cleared on every edit-mode exit so a later placed-facility
        // edit (long-press) never wrongly routes through the buy path.
        private bool isPendingPurchase;
        private FacilityNo pendingPurchaseNo;

        [Inject]
        public void Construct(
            IReadOnlyFacilityEditState editState,
            IFacilityEditService editService,
            IFacilityStore facilityStore,
            FacilitySpawner facilitySpawner,
            TilemapBuilder tilemapBuilder,
            PassabilityManager passability,
            ICmsProvider cms,
            IReadOnlyFriendVisitState friendVisitState)
        {
            this.editState = editState;
            this.editService = editService;
            this.facilityStore = facilityStore;
            this.facilitySpawner = facilitySpawner;
            this.tilemapBuilder = tilemapBuilder;
            this.passability = passability;
            this.cms = cms;
            this.friendVisitState = friendVisitState;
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
            FacilityClickHandler.FacilityPendingPurchaseRequested += OnFacilityPendingPurchaseRequested;
            FacilityClickHandler.FacilityDragStarted += OnFacilityDragStarted;
            FacilityClickHandler.FacilityDragMoved += OnFacilityDragMoved;
        }

        private void OnDisable()
        {
            FacilityClickHandler.FacilityLongPressed -= OnFacilityEnterEdit;
            FacilityClickHandler.FacilityInventoryPlacementRequested -= OnFacilityEnterEdit;
            FacilityClickHandler.FacilityPendingPurchaseRequested -= OnFacilityPendingPurchaseRequested;
            FacilityClickHandler.FacilityDragStarted -= OnFacilityDragStarted;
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
            // VISITOR READ-ONLY: facility edit moves/keeps/stores the OWN player's facilities (all
            // own-state mutations), so edit mode must never be entered in a friend's homestead.
            // Belt-and-suspenders — visitor facilities are spawned WITHOUT a FacilityClickHandler
            // (FacilitySpawner visitor path), so this long-press/placement seam is normally
            // unreachable while visiting.
            if (friendVisitState != null && friendVisitState.IsVisiting)
            {
                return;
            }
            // Store-backed edit (long-press a placed facility, or 보관-tab placement of an
            // already-bought Inventory facility). Never a pending purchase — clear the flag so a
            // prior aborted buy-flow can't leak its context into this session.
            isPendingPurchase = false;
            editService.Enter(facilityId);
        }

        // Buy-category tray click: open edit mode for a not-yet-bought facility. There is no real
        // FacilityId yet, so the session is keyed by the sentinel and the chosen FacilityNo;
        // facility/buy is deferred to OK (BuyPlaceAsync) / Keep (BuyKeepAsync). Enter(sentinel)
        // flips IsEditing, which both drives EnterEditMode here AND hides the tray (HomesteadHud
        // rides the same edge) — identical to every other facility edit.
        private void OnFacilityPendingPurchaseRequested(FacilityNo facilityNo)
        {
            // VISITOR READ-ONLY: a pending-purchase edit ends in facility/buy — a forbidden own-state
            // mutation in a friend's homestead. Never enter it while visiting.
            if (friendVisitState != null && friendVisitState.IsVisiting)
            {
                return;
            }
            isPendingPurchase = true;
            pendingPurchaseNo = facilityNo;
            editService.Enter(PendingPurchaseSentinelId);
        }

        private void OnEditingChanged(bool isEditing)
        {
            if (isEditing)
            {
                if (isPendingPurchase)
                {
                    EnterPendingPurchaseEditMode(pendingPurchaseNo);
                }
                else
                {
                    EnterEditMode(editState.EditingFacilityId.Value);
                }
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

            CmsFacilityRow cmsRow = cms.GetFacility(facility.No);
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

            if (actionBar != null)
            {
                actionBar.Show();
                // Grey out / disable Keep for facilities that cannot be stored.
                actionBar.SetKeepInteractable(cmsRow.IsKeepable);
            }
        }

        // Pending-purchase entry (buy-category tray click, Decision A1 — WYSIWYG preview for the
        // OK/place intent). Mirrors EnterEditMode's Inventory branch but resolves the CMS row from
        // the chosen FacilityNo directly (the facility is NOT bought, so it is absent from
        // FacilityStore and there is no FacilityId to look up). The preview GO is spawned via
        // FacilitySpawner keyed by the sentinel id; it renders dimmed exactly like an
        // inventory-placement preview and is reconciled on the awaited BuyPlaceAsync response
        // (despawned on success, kept on failure). The Keep intent (BuyKeepAsync) has no in-world
        // result (Decision A2) — the same preview simply gets despawned with no API on Keep, since
        // a buy-to-storage facility is never placed in the world.
        private void EnterPendingPurchaseEditMode(FacilityNo facilityNo)
        {
            CmsFacilityRow cmsRow = cms.GetFacility(facilityNo);
            if (cmsRow == null || cmsRow.IsInvalid())
            {
                Debug.LogWarning(
                    $"[FacilityEditController] Pending-purchase CMS row not found for FacilityNo {facilityNo}.");
                editService.Exit();
                return;
            }

            editingFacilityId = PendingPurchaseSentinelId;
            // A pending-purchase facility is conceptually Inventory→Placed: it has no prior placed
            // position, so OK always counts as a placement (HandleOkClickedAsync's stateChanged).
            originalState = EFacilityState.Inventory;
            currentDirection = 0;
            originalDirection = 0;
            currentWidth = cmsRow.Width;
            currentHeight = cmsRow.Height;

            Vector3Int centerCell = grid != null
                ? grid.WorldToCell(UnityEngine.Camera.main.transform.position)
                : Vector3Int.zero;
            // Same nearest-confirmable-anchor search as the Inventory branch, so the preview never
            // spawns onto a blocked cell where OK would be impossible to satisfy.
            Vector3Int anchor = FindNearestPlaceableAnchor(centerCell, cmsRow.Width, cmsRow.Height);
            currentFacilityGo = facilitySpawner.SpawnInventoryFacility(
                PendingPurchaseSentinelId, facilityNo, anchor.x, anchor.y);
            if (currentFacilityGo == null)
            {
                editService.Exit();
                return;
            }
            currentTileX = anchor.x;
            currentTileY = anchor.y;
            originalTileX = anchor.x;
            originalTileY = anchor.y;

            var facilityRenderer = currentFacilityGo.GetComponent<SpriteRenderer>();
            int facilitySortingOrder = facilityRenderer != null ? facilityRenderer.sortingOrder : 0;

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

            if (actionBar != null)
            {
                actionBar.Show();
                // Keep stores the facility into 보관 (BuyKeepAsync, state=Inventory) — allowed only
                // when the facility is keepable, matching the placed-facility edit rule.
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
            // Always clear the pending-purchase context on exit so a subsequent placed-facility
            // edit (long-press) can never route OK/Keep through the buy path. The OK/Keep success
            // handlers despawn the sentinel preview themselves BEFORE calling Exit; this is the
            // catch-all for the Back / failure / no-change paths.
            isPendingPurchase = false;
        }

        private void HandleBackClicked()
        {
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
            bool positionChanged = currentTileX != originalTileX || currentTileY != originalTileY;
            bool directionChanged = currentDirection != originalDirection;
            bool stateChanged = originalState == EFacilityState.Inventory;

            if (!positionChanged && !directionChanged && !stateChanged)
            {
                editService.Exit();
                return;
            }

            // Pre-flight passability check: if any footprint cell is blocked, abort
            // and toast the player. This is the CLIENT-SIDE placement gate (posture 3a) — the
            // go server / localbackend do NOT validate placement, so a blocked footprint must
            // never send the OK packet. The red-tile overlay (FacilityEditTileOverlay) already
            // shows this visually; the toast makes the refusal explicit.
            if (HasBlockedFootprintCell())
            {
                ToastMsg.Show(CmsLocalization.Get("ConstraintMessage", "Loc_CannotPlace", "배치할 수 없습니다."));
                return;
            }

            if (isPendingPurchase)
            {
                await HandlePendingPurchaseOkAsync();
                return;
            }

            bool moved = await editService.ConfirmMoveAsync(
                editingFacilityId, currentTileX, currentTileY, currentDirection);

            if (moved)
            {
                editService.Exit();
            }
            else
            {
                RevertVisualToOriginal();
                ToastMsg.Show("이동에 실패했습니다.");
            }
        }

        // OK on a pending-purchase preview: fire facility/buy with state=Placed at the previewed
        // (x,y,dir). Reconciliation rides the AWAITED response (carrying the real minted facility),
        // NOT a global FacilityBuy event — a concurrent grant/mail/tutorial FacilityBuy carries a
        // different real id and could otherwise despawn the wrong preview.
        //   • Success: despawn the sentinel preview, then Exit. FacilityStore ingests the real
        //     FacilityBuy and FacilitySpawner renders the real facility at the same (x,y,dir) —
        //     exactly one GO. The controller does NOT trigger that spawn; it only removes the
        //     sentinel so there is no duplicate.
        //   • Failure: KEEP the sentinel preview + toast the reject code + KEEP edit mode open
        //     (mirror of the move-path moved==false branch — revert visual, no Exit), so the
        //     player can adjust and retry.
        private async UniTask HandlePendingPurchaseOkAsync()
        {
            NetworkResponse<FacilityBuy> response = await editService.BuyPlaceAsync(
                pendingPurchaseNo, currentTileX, currentTileY, currentDirection);

            if (response.IsSuccess)
            {
                FacilityId despawnId = editingFacilityId;
                // The awaited response carries the real minted Placed facility. We must render it
                // OURSELVES: FacilitySpawner's FacilityStore-change reaction does NOT spawn a
                // newly-bought placed facility (it only respawns level-changed storage), so
                // despawning the sentinel alone would leave NOTHING in-world until a reload
                // (the "재화는 소모됐는데 배치가 안 되고, 재접속하면 배치됨" bug). Despawn the sentinel
                // preview, then spawn the real placed facility at its server-confirmed (x,y,dir).
                Facility placed = response.Data?.Facility;
                currentWidth = 0;
                currentHeight = 0;
                editService.Exit();
                facilitySpawner.Despawn(despawnId);
                if (placed != null)
                {
                    facilitySpawner.SpawnPlacedFacility(placed);
                }
            }
            else
            {
                // Failure: keep the sentinel preview AND edit mode open so the player can adjust
                // and retry. Do NOT toast here — the reject code (materials-short / max-count) is a
                // handle:toast ServerError that ServerErrorService already surfaces for both the go
                // server (OnServerError) and the localbackend (Proto on the bus). A manual toast
                // would double up. Only the visual position is reverted to the previewed anchor.
                RevertVisualToOriginal();
            }
        }

        private async UniTask HandleKeepClickedAsync()
        {
            // Pending-purchase Keep = buy-to-storage (BuyKeepAsync, state=Inventory). Unlike the
            // already-bought Inventory case below, this facility does NOT exist server-side yet, so
            // Keep is a real buy (into 보관), not a local cancel. Must branch BEFORE the
            // originalState==Inventory cancel shortcut, which would otherwise treat it as a no-op.
            if (isPendingPurchase)
            {
                await HandlePendingPurchaseKeepAsync();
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

            bool kept = await editService.KeepAsync(editingFacilityId);

            if (kept)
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

        // Keep on a pending-purchase preview: fire facility/buy with state=Inventory (buy into
        // 보관). Decision A2 — the Keep intent has NO in-world result, so on success the sentinel
        // preview is simply despawned (the bought facility lives only in 보관, no GO). Reconciles
        // off the AWAITED response, same rationale as the OK path.
        //   • Success: despawn the sentinel preview, Exit.
        //   • Failure: KEEP the preview + edit mode open; the reject code is toasted by
        //     ServerErrorService (handle:toast), so no manual toast here.
        private async UniTask HandlePendingPurchaseKeepAsync()
        {
            NetworkResponse<FacilityBuy> response = await editService.BuyKeepAsync(pendingPurchaseNo);

            if (response.IsSuccess)
            {
                FacilityId despawnId = editingFacilityId;
                currentWidth = 0;
                currentHeight = 0;
                editService.Exit();
                facilitySpawner.Despawn(despawnId);
            }
            // Failure: nothing to revert (Keep does not move the preview); leave the preview and
            // edit mode as-is so the player can retry. ServerErrorService surfaces the reject code.
        }

        private void HandleRotationClicked()
        {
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

        // Re-arm the grab-offset capture for each new drag. dragOffsetInitialized is also
        // cleared on edit-mode entry, but a single edit session can hold several drags
        // (drag → release → drag again before OK). Without this reset the second drag's first
        // OnFacilityDragMoved would skip the offset recompute and reuse the first drag's offset,
        // teleporting the facility by the difference between the two grab points.
        private void OnFacilityDragStarted()
        {
            dragOffsetInitialized = false;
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
