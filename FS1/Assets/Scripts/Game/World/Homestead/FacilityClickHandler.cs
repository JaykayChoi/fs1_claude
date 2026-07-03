using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Core.UI;
using FS1.Models.Application;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using VContainer;

// ═══════════════════════════════════════════════════════════════════════════════
// MULTI-INSTANCE SHARED STATE CONTRACT
//
// There are N FacilityClickHandler instances active at the same time (one per
// placed facility). All N instances run Update() every frame. State fields that
// are reset by instances must follow strict rules to avoid race conditions:
//
//   IInteractionState.IsCameraMovedSincePress
//     - SET to true  : CameraFollow (when camera actually moves past threshold)
//     - SET to false : The ONE instance that received the press — at press-start only
//     - NEVER reset  : at release, in OnDisable, or by any other instance
//
//   Why? On release, ALL N instances execute the releasedThisFrame branch. If any
//   instance resets IsCameraMovedSincePress to false there, the instance that OWNS
//   the press might read it after another instance has already cleared it, causing
//   FacilityClicked to fire even though the camera did move.
//
// [DefaultExecutionOrder(100)] ensures this component runs AFTER CameraFollow
// (default order 0), so IsCameraMovedSincePress is already set to true by the
// camera before any FacilityClickHandler reads it on release.
// ═══════════════════════════════════════════════════════════════════════════════

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    [DefaultExecutionOrder(100)]
    public sealed class FacilityClickHandler : MonoBehaviour
    {
        private const float LongPressDuration = 1f;

        public static event Action<FacilityId> FacilityClicked;
        public static event Action<FacilityId> FacilityLongPressed;
        public static event Action<FacilityId> FacilityInventoryPlacementRequested;

        // Raised by a BUY-category tray click to open facility edit mode WITHOUT a prior
        // purchase: nothing is bought yet, so there is no FacilityId / FacilityStore record —
        // only the chosen FacilityNo. FacilityEditController spawns a local WYSIWYG preview keyed
        // by a sentinel id and defers facility/buy to the OK/Keep confirm. Parallels
        // FacilityInventoryPlacementRequested (which carries a real, already-bought FacilityId for
        // the 보관-tab placement path); the two paths stay distinct and must not be merged.
        public static event Action<FacilityNo> FacilityPendingPurchaseRequested;

        public static event Action<Vector3Int> FacilityDragMoved;

        // Raised the instant a facility grab begins (isDragging false→true). Parallels
        // FacilityDragMoved. FacilityEditController uses it to re-arm its per-drag grab-offset:
        // the offset is captured on the FIRST FacilityDragMoved after each start, so without a
        // start signal a SECOND drag within the same edit session (drag → release → drag again
        // before OK) would reuse the first drag's offset and teleport the facility by the
        // difference between the two grab points.
        public static event Action FacilityDragStarted;

        public static void NotifyInventoryPlacementRequested(FacilityId facilityId)
        {
            FacilityInventoryPlacementRequested?.Invoke(facilityId);
        }

        public static void NotifyPendingPurchaseRequested(FacilityNo facilityNo)
        {
            FacilityPendingPurchaseRequested?.Invoke(facilityNo);
        }

        private IInteractionState interaction;
        private IReadOnlyFacilityEditState facilityEditState;
        private IReadOnlyBottomTrayState bottomTrayState;
        private IReadOnlyBuildPlacementState buildPlacementState;
        private IReadOnlyGameplayInputBlockState input;
        private IInputBoundaryService inputBoundary;

        private FacilityId facilityId;
        private SpriteRenderer sr;
        private Grid grid;

        // The world camera, resolved lazily through the MainCamera property — NOT cached in
        // Awake. Camera.main does an internal scan, so the resolved value is cached, but it is
        // re-acquired whenever the reference is null, INCLUDING Unity's "fake null" for a
        // DESTROYED camera. Required because the in-game Home↔Ocean transition loads
        // HomesteadScene ADDITIVELY: a facility's Awake() can run while OceanScene (and its
        // MainCamera-tagged camera) is still loaded, so a Camera.main captured in Awake may point
        // at the Ocean camera — destroyed at reveal — leaving a dangling reference that throws
        // MissingReferenceException on ScreenToWorldPoint. Any code resolving Camera.main in a
        // Homestead scene object must re-acquire it lazily for this exact reason.
        private UnityEngine.Camera mainCamera;

        private bool isPressed;
        private float pressStartTime;
        private bool longPressTriggered;
        private bool isDragging;

        // True when the current press began while the bottom tray was open
        // (construction mode). Captured at press-start so the tap/long-press
        // decision uses the mode that was active when the gesture started.
        private bool pressedInBuildMode;

        // Tracks the last grid cell position sent via FacilityDragMoved.
        // FacilityDragMoved is only raised when the cell actually changes, avoiding
        // redundant model updates while the pointer stays within the same cell.
        private Vector3Int lastDragCell;

        // Previous-frame "is THIS facility the one being edited" state, used to detect the
        // rising edge of edit mode for this instance. The long-press entry case (press held
        // on the sprite, finger never lifted, edit mode opens) needs to start a drag without a
        // fresh press — that rising edge is the only sanctioned non-press grab trigger. See
        // HandleEditModeDrag for why the old every-frame re-arm was removed.
        //
        // Self-heals on exit: when edit mode for this facility ends, Update writes false back
        // here (the isThisFacilityEditing assignment), so a later re-entry is seen as a fresh
        // rising edge. No explicit exit hook is needed; OnDisable also resets it for pooled
        // re-enable.
        private bool wasEditingThisFacility;

        // Lazily resolves the world camera and re-acquires it when the cached reference is null
        // (including a destroyed camera's fake-null — see the mainCamera field). Returns null
        // only when no MainCamera-tagged camera exists; callers guard against that.
        private UnityEngine.Camera MainCamera
        {
            get
            {
                if (mainCamera == null)
                {
                    mainCamera = UnityEngine.Camera.main;
                }
                return mainCamera;
            }
        }

        [Inject]
        public void Construct(
            IInteractionState interaction,
            IReadOnlyFacilityEditState facilityEditState,
            IReadOnlyBottomTrayState bottomTrayState,
            IReadOnlyBuildPlacementState buildPlacementState,
            IReadOnlyGameplayInputBlockState input,
            IInputBoundaryService inputBoundary)
        {
            this.interaction = interaction;
            this.facilityEditState = facilityEditState;
            this.bottomTrayState = bottomTrayState;
            this.buildPlacementState = buildPlacementState;
            this.input = input;
            this.inputBoundary = inputBoundary;
        }

        private void Awake()
        {
            sr = GetComponentInChildren<SpriteRenderer>();
        }

        public void Setup(FacilityId id)
        {
            facilityId = id;
        }

        public void SetGrid(Grid grid)
        {
            this.grid = grid;
        }

        private void Update()
        {
            // Cinematic / tutorial "world tap lock": when world interaction is blocked, the
            // ENTIRE Update body short-circuits — no tap, long-press, OR edit-mode drag. World
            // tap was previously ungated; this is the world-interaction surface of the maximum
            // input lock. Race-safe under the multi-instance contract above: it reads only the
            // aggregated bool and touches no shared press/camera state.
            if (input != null && input.IsWorldInteractionBlocked.Value)
            {
                return;
            }

            // Pointer.current is the unified primary pointer: it resolves to Mouse in the editor
            // Game view and to Touchscreen on device / in the Device Simulator. Touch is NOT
            // synthesized onto Mouse.current, so reading Mouse here would miss every touch tap — the
            // same trap OceanCamera documents. press / position below come from whichever device is
            // active; the multi-touch pinch cancellation further down still reads Touchscreen directly.
            Pointer pointer = Pointer.current;
            if (pointer == null)
            {
                return;
            }

            // During placement mode (PlacementInputBinder active), all tap and long-press
            // handling is suppressed. The placement binder has its own confirm logic.
            if (buildPlacementState != null && buildPlacementState.IsPlacing.Value)
            {
                return;
            }

            bool pressedThisFrame = pointer.press.wasPressedThisFrame;
            bool releasedThisFrame = pointer.press.wasReleasedThisFrame;
            bool isHeld = pointer.press.isPressed;
            Vector2 pointerScreenPos = pointer.position.ReadValue();

            bool isEditing = facilityEditState != null && facilityEditState.IsEditing.Value;
            FacilityId editingId = facilityEditState != null
                ? facilityEditState.EditingFacilityId.Value
                : default;
            bool isThisFacilityEditing = isEditing && facilityId.Equals(editingId);

            // Rising edge: edit mode just became active for THIS facility while the pointer is
            // still held (long-press entry). The press necessarily landed on this sprite — that
            // is what fired the long-press — so a drag may begin here without a fresh press.
            // One-shot: true for exactly this frame, never re-armed on later held frames.
            // Computed (and wasEditingThisFacility advanced) BEFORE the idle short-circuit so the
            // edit-mode edge tracking stays correct on every frame regardless of the early-out.
            bool editJustEnteredWhileHeld =
                isThisFacilityEditing && !wasEditingThisFacility && isHeld && !pressedThisFrame;
            wasEditingThisFacility = isThisFacilityEditing;

            // Idle short-circuit — the single biggest per-frame cost saver. N of these handlers run
            // Update() every frame (one per placed facility). When THIS facility is not being edited
            // and there is no pointer activity to process this frame (no fresh press, not held, no
            // release), everything below is a guaranteed no-op: isPressed can only be true while the
            // pointer is held, so the pinch / long-press / release branches all stay dormant.
            // Returning here skips UIToolkitHitTest, which was otherwise run every frame × every
            // facility even while idle — the client's one systemic per-frame allocation source.
            if (!isThisFacilityEditing && !pressedThisFrame && !isHeld && !releasedThisFrame)
            {
                return;
            }

            // overUI: pointer is over a UI Toolkit panel or a UGUI object — suppresses starting a
            // world drag / tap. Computed only past the idle short-circuit, so the hit-test runs at
            // most on frames with real pointer activity or an active edit on this facility.
            bool overUI = UIToolkitHitTest.IsPointerOverUIToolkit(pointerScreenPos)
                || (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject());

            // Edit mode: delegate entirely to HandleEditModeDrag for the facility being edited.
            if (isThisFacilityEditing && grid != null)
            {
                HandleEditModeDrag(
                    pressedThisFrame, releasedThisFrame, isHeld, pointerScreenPos, overUI,
                    editJustEnteredWhileHeld);
                return;
            }

            if (overUI)
            {
                return;
            }

            if (pressedThisFrame)
            {
                UnityEngine.Camera cam = MainCamera;
                if (cam == null)
                {
                    return;
                }
                Vector2 worldPos = cam.ScreenToWorldPoint(pointerScreenPos);

                // Two-phase hit test. bounds.Contains is the cheap AABB broad-phase;
                // SpriteHitTest.Contains is the precise alpha-outline narrow-phase that
                // rejects clicks on transparent corners of the bounding box. Ordering
                // matters: the bounds check must come FIRST as a short-circuit so the
                // narrow-phase (and its one-time per-sprite shape build) only runs when
                // the point is already inside the box.
                if (sr != null
                    && sr.bounds.Contains(new Vector3(worldPos.x, worldPos.y, sr.bounds.center.z))
                    && SpriteHitTest.Contains(sr, worldPos))
                {
                    isPressed = true;
                    pressStartTime = Time.time;
                    longPressTriggered = false;
                    pressedInBuildMode = bottomTrayState != null && bottomTrayState.IsOpen.Value;

                    // ── IsCameraMovedSincePress reset contract ───────────────────────────
                    // Reset here (press-start) and NOWHERE ELSE.
                    //
                    // At release, all N FacilityClickHandler instances run the
                    // releasedThisFrame branch. If we reset the flag there, a non-owning
                    // instance clears it before the owning instance reads it, allowing
                    // FacilityClicked to fire even after a camera drag. Keep the reset
                    // exclusively at press-start where only the matching instance runs it
                    // (because the hit-test above filters out non-hit instances).
                    interaction?.SetCameraMovedSincePress(false);
                }
            }

            // ── Pinch-zoom cancellation ──────────────────────────────────────────────────
            // When the user adds a second finger (pinch), cancel the pending tap/long-press.
            // This prevents a facility click from firing when the user lifts both fingers
            // after a pinch-zoom gesture that started on top of a facility.
            //
            // Skip this check on pressedThisFrame to avoid false cancellation:
            // a fast single tap may coincide with a stale Ended-phase slot in the touch
            // array lingering for one frame, making activeTouches appear as 2.
            //
            // Count only press.isPressed slots — slot indices may hold Ended-phase entries.
            //
            // Do NOT clear longPressTriggered here: if long-press already fired,
            // IsEditing is true and must remain so.
            if (isPressed && !pressedThisFrame && Touchscreen.current != null)
            {
                int activeTouches = 0;
                foreach (var t in Touchscreen.current.touches)
                {
                    if (t.press.isPressed)
                    {
                        activeTouches++;
                    }
                }
                if (activeTouches >= 2)
                {
                    isPressed = false;
                }
            }

            if (isPressed && isHeld && !longPressTriggered)
            {
                if (Time.time - pressStartTime >= LongPressDuration)
                {
                    longPressTriggered = true;
                    isPressed = false;
                    FacilityLongPressed?.Invoke(facilityId);
                }
            }

            if (releasedThisFrame)
            {
                // Fire a facility tap action only when:
                //   - this instance owns the press (isPressed == true)
                //   - long-press did not already fire (would open edit mode instead)
                //   - edit mode is not already active (edit-mode drag released)
                //   - the camera did NOT move since the press started
                //     (IsCameraMovedSincePress prevents popup/edit after a drag that
                //      started on a facility sprite)
                bool cameraMoved = interaction != null && interaction.IsCameraMovedSincePress.Value;
                if (isPressed && !longPressTriggered && !isEditing && !cameraMoved)
                {
                    HandleFacilityTap();
                }
                isPressed = false;

                // IsCameraMovedSincePress is intentionally NOT reset here.
                // See the multi-instance contract at the top of this file.
            }
        }

        // Shared tap handler for both construction and non-construction modes.
        // In construction mode (pressedInBuildMode), a tap enters facility edit mode.
        // In normal mode, a tap opens the production popup.
        // This unification lets both modes share the same press-tracking logic in
        // Update(), with only the tap outcome differing.
        private void HandleFacilityTap()
        {
            // Claim this frame's gesture at the world boundary. The HUD subscriber opens the popup
            // deferred (next frame), so the opening tap can't leak into it; this claim additionally
            // arms the panel-root backstop guard against any future subscriber that might open UI
            // synchronously this frame. Safe: the tap only fires when the press was not over UI.
            inputBoundary?.ClaimWorldReleaseGesture();

            if (pressedInBuildMode)
            {
                FacilityLongPressed?.Invoke(facilityId);
            }
            else
            {
                FacilityClicked?.Invoke(facilityId);
            }
        }

        private void HandleEditModeDrag(
            bool pressedThisFrame, bool releasedThisFrame, bool isHeld,
            Vector2 pointerScreenPos, bool overUI, bool editJustEnteredWhileHeld)
        {
            // overUI is true when the pointer is over the screen-space FacilityEditActionBar
            // (or any registered UI Toolkit panel) — it suppresses starting a world facility
            // drag from a button press. IsDragBlockedByButton is the legacy equivalent from the
            // old world-space radial UI; kept here harmlessly (nothing sets it now) so the guard
            // still reads it. The action bar sits far from the facility, so a bar press also fails
            // the sprite hit test below — overUI is the robust, position-independent guard.
            bool dragBlocked = interaction != null && interaction.IsDragBlockedByButton.Value;

            // Facility drag begins ONLY from:
            //   - a fresh press (pressedThisFrame) that lands ON the facility sprite, or
            //   - the long-press entry frame (editJustEnteredWhileHeld) — the press is already
            //     proven to be on the sprite (that is what fired the long-press).
            //
            // The grab region is the facility's alpha-outline silhouette (SpriteHitTest below),
            // the SAME precise two-phase test the non-edit tap path uses — NOT a circle. The old
            // edit-circle region was sprite-extent + 1.8 cells, so a press on empty ground near
            // the facility grabbed it; the requirement is "grab only when the gesture starts ON
            // the facility", which the silhouette test expresses exactly.
            //
            // The old `!isDragging && isHeld` every-frame re-arm was REMOVED. It re-tested the
            // region each frame using the CURRENT pointer position with no memory of where the
            // press STARTED, so a camera-pan drag begun on empty ground got hijacked into a
            // facility move the instant the pointer — or the world point under a still finger as
            // the camera panned — crossed onto the sprite. A press that starts off the facility
            // must now stay a camera pan for its whole lifetime.
            //
            // The entry one-shot is additionally gated by IsCameraMovedSincePress: if the camera
            // has already moved since the press, the gesture is unambiguously a pan, so refuse
            // the grab. (A normal long-press holds the finger still, so this stays false there.)
            // pressedThisFrame is intentionally NOT gated by it — a brand-new press has no
            // meaningful "moved since press" history yet, and the value would be stale anyway:
            // the only code that resets the flag to false at press-start is the NON-edit press
            // branch in Update, which sits below the isThisFacilityEditing early return, so a
            // press made while already in edit mode never clears it. Net invariant (load-bearing
            // for any future reader): once in edit mode, IsCameraMovedSincePress may remain
            // stale-true from an earlier pan, so only the one-shot — never pressedThisFrame —
            // may consult it.
            bool cameraMoved = interaction != null && interaction.IsCameraMovedSincePress.Value;
            bool startGrab = pressedThisFrame || (editJustEnteredWhileHeld && !cameraMoved);

            if (startGrab && !dragBlocked && !overUI)
            {
                UnityEngine.Camera cam = MainCamera;
                if (cam != null)
                {
                    Vector2 worldPos2D = cam.ScreenToWorldPoint(pointerScreenPos);

                    // Two-phase hit test, identical to the non-edit tap path: cheap AABB
                    // broad-phase (bounds.Contains) then the precise alpha-outline narrow-phase
                    // (SpriteHitTest.Contains), which rejects presses on transparent corners of
                    // the bounding box. `sr` is this handler's own facility renderer (resolved in
                    // Awake); in edit mode this handler lives on the facility being edited —
                    // including the inventory-preview object — so it is the correct sprite.
                    if (sr != null
                        && sr.bounds.Contains(
                            new Vector3(worldPos2D.x, worldPos2D.y, sr.bounds.center.z))
                        && SpriteHitTest.Contains(sr, worldPos2D))
                    {
                        // Fire the start signal only on the real false→true edge so the
                        // controller re-arms its grab-offset for THIS drag. Guard against a
                        // redundant raise if the block is ever re-entered while already dragging.
                        if (!isDragging)
                        {
                            FacilityDragStarted?.Invoke();
                        }
                        isDragging = true;
                        interaction?.SetDraggingFacility(true);
                    }
                }
            }

            // Skip movement on the press frame to prevent an immediate jump:
            // on the frame the button goes down, the pointer hasn't moved yet so
            // WorldToCell would snap the facility to the click position immediately.
            if (isDragging && isHeld && !pressedThisFrame)
            {
                UnityEngine.Camera cam = MainCamera;
                if (cam != null)
                {
                    Vector2 worldPos2D = cam.ScreenToWorldPoint(pointerScreenPos);
                    Vector3Int cellPos = grid.WorldToCell(new Vector3(worldPos2D.x, worldPos2D.y, 0f));

                    // Only raise the event when the cell actually changes — avoids redundant
                    // model updates (and their downstream repaint cost) every frame.
                    if (cellPos != lastDragCell)
                    {
                        lastDragCell = cellPos;
                        FacilityDragMoved?.Invoke(cellPos);
                    }
                }
            }

            if (releasedThisFrame)
            {
                isDragging = false;
                interaction?.SetDraggingFacility(false);
            }
        }

        private void OnDisable()
        {
            // Clean up instance state so a pooled/re-enabled instance starts fresh.
            isPressed = false;
            isDragging = false;
            pressedInBuildMode = false;
            wasEditingThisFacility = false;

            // Only clear the shared IsDraggingFacility flag when THIS instance owns the
            // active edit drag. If another facility is being dragged, leave the flag alone.
            bool isEditing = facilityEditState != null && facilityEditState.IsEditing.Value;
            FacilityId editingId = facilityEditState != null
                ? facilityEditState.EditingFacilityId.Value
                : default;
            if (isEditing && facilityId.Equals(editingId))
            {
                interaction?.SetDraggingFacility(false);
            }
        }

#if UNITY_EDITOR
        // Designer aid: draws the actual clickable region (the alpha-outline the
        // press hit test judges against) in the Scene view while this facility is
        // selected during Play mode, so the click area can be verified visually.
        // Editor-only — the entire method is compiled out of player builds.
        private void OnDrawGizmosSelected()
        {
            // Gizmos can run outside Play mode, before Awake caches `sr`, so
            // re-fetch defensively. Draw nothing (never throw) when there is no
            // renderer, no sprite, or no physics-shape outline.
            SpriteRenderer renderer = sr != null ? sr : GetComponentInChildren<SpriteRenderer>();
            if (renderer == null || renderer.sprite == null)
            {
                return;
            }

            IReadOnlyList<Vector2[]> paths = SpriteHitTest.GetShapePaths(renderer.sprite);
            if (paths.Count == 0)
            {
                return;
            }

            Gizmos.color = Color.green;
            for (int p = 0; p < paths.Count; p++)
            {
                // Paths from the cache are guaranteed to have >= 3 vertices —
                // degenerate paths are filtered at build time in SpriteHitTest,
                // so the drawn outline always equals what the hit test judges.
                Vector2[] path = paths[p];
                int count = path.Length;

                // Map each local outline point to world space through the SAME
                // transform the hit test inverts through (renderer.transform, which
                // may be a child of this GameObject) and apply the SAME flipX
                // mirroring (negate local x before transform when flipX). This
                // guarantees the drawn loop equals the judged region exactly.
                for (int i = 0; i < count; i++)
                {
                    Vector2 a = path[i];
                    Vector2 b = path[(i + 1) % count];
                    if (renderer.flipX)
                    {
                        a.x = -a.x;
                        b.x = -b.x;
                    }
                    Vector3 worldA = renderer.transform.TransformPoint(a);
                    Vector3 worldB = renderer.transform.TransformPoint(b);
                    Gizmos.DrawLine(worldA, worldB);
                }
            }
        }
#endif
    }
}
#pragma warning restore 618
