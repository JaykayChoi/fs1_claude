using System;
using System.Collections.Generic;
using System.Linq;
using FS1.Cms;
using FS1.Models.Application;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using VContainer;

// RuntimePanelUtils.ScreenToPanel carries an obsolete tag but remains the supported
// API for screen→panel coordinate conversion in UI Toolkit runtime panels.
#pragma warning disable 618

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
        public static event Action<Vector3Int> FacilityDragMoved;

        public static void NotifyInventoryPlacementRequested(FacilityId facilityId)
        {
            FacilityInventoryPlacementRequested?.Invoke(facilityId);
        }

        // UI Toolkit documents registered here are used by IsPointerOverUIToolkit.
        // Must be registered via RegisterUIDocument / UnregisterUIDocument rather than
        // discovered with FindObjectsOfType — avoids per-frame allocation and order issues.
        private static readonly List<UIDocument> uiDocuments = new();

        public static void RegisterUIDocument(UIDocument doc)
        {
            if (doc != null && !uiDocuments.Contains(doc))
            {
                uiDocuments.Add(doc);
            }
        }

        public static void UnregisterUIDocument(UIDocument doc)
        {
            uiDocuments.Remove(doc);
        }

        public static bool IsPointerOverUIToolkit(Vector2 screenPos)
        {
            // Purge destroyed documents defensively — avoids null-ref and list growth.
            uiDocuments.RemoveAll(d => d == null);

            foreach (var doc in uiDocuments)
            {
                var root = doc.rootVisualElement;
                if (root?.panel == null)
                {
                    continue;
                }

                // RuntimePanelUtils.ScreenToPanel converts screen coords to panel coords
                // but does NOT flip the Y axis. Screen space is Y-up (origin = bottom-left),
                // panel space is Y-down (origin = top-left). We must flip manually.
                var rawPos = RuntimePanelUtils.ScreenToPanel(root.panel, screenPos);
                float panelH = root.panel.visualTree.layout.height;
                var panelPos = new Vector2(rawPos.x, panelH - rawPos.y);

                var picked = root.panel.Pick(panelPos);

                // Walk up the ancestor chain looking for a game-defined class. Pick can
                // return a Unity-internal element (e.g. unity-content-container inside a
                // ScrollView's empty area). Without walking up, an empty scroll region
                // inside a popup wouldn't block world input. The walk stops at any element
                // whose class list contains at least one non-"unity-" entry.
                for (VisualElement cursor = picked; cursor != null; cursor = cursor.parent)
                {
                    if (cursor.GetClasses().Any(c => !c.StartsWith("unity-")))
                    {
                        return true;
                    }
                }

                // Also check explicit "ui-block" overlay elements that cover world areas
                // (e.g. the bottom tray panel background).
                foreach (VisualElement blocker in root.Query<VisualElement>(className: "ui-block").ToList())
                {
                    if (blocker.worldBound.Contains(panelPos))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private IInteractionState interaction;
        private IReadOnlyFacilityEditState facilityEditState;
        private IReadOnlyBottomTrayState bottomTrayState;
        private IReadOnlyBuildPlacementState buildPlacementState;
        private IReadOnlyGameplayInputBlockState input;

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
            IReadOnlyGameplayInputBlockState input)
        {
            this.interaction = interaction;
            this.facilityEditState = facilityEditState;
            this.bottomTrayState = bottomTrayState;
            this.buildPlacementState = buildPlacementState;
            this.input = input;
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

            // This component uses Mouse.current as the unified pointer for both mouse
            // and touch (InputSystem synthesizes mouse events from touch). No separate
            // touch path is needed here; CameraFollow handles the touch-specific logic.
            if (Mouse.current == null)
            {
                return;
            }

            // During placement mode (PlacementInputBinder active), all tap and long-press
            // handling is suppressed. The placement binder has its own confirm logic.
            if (buildPlacementState != null && buildPlacementState.IsPlacing.Value)
            {
                return;
            }

            bool pressedThisFrame = Mouse.current.leftButton.wasPressedThisFrame;
            bool releasedThisFrame = Mouse.current.leftButton.wasReleasedThisFrame;
            bool isHeld = Mouse.current.leftButton.isPressed;
            Vector2 mouseScreenPos = Mouse.current.position.ReadValue();
            bool overUI = IsPointerOverUIToolkit(mouseScreenPos)
                || (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject());

            bool isEditing = facilityEditState != null && facilityEditState.IsEditing.Value;
            FacilityId editingId = facilityEditState != null
                ? facilityEditState.EditingFacilityId.Value
                : default;

            // Edit mode: delegate entirely to HandleEditModeDrag for the facility being edited.
            if (isEditing && facilityId.Equals(editingId) && grid != null)
            {
                HandleEditModeDrag(pressedThisFrame, releasedThisFrame, isHeld, mouseScreenPos, overUI);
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
                Vector2 worldPos = cam.ScreenToWorldPoint(mouseScreenPos);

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
            Vector2 mouseScreenPos, bool overUI)
        {
            // Start dragging on fresh press OR when edit mode activated while button is
            // already held (e.g. long-press triggered while holding the pointer).
            // Drag area is the full edit circle, not just the sprite bounds.
            //
            // overUI is true when the pointer is over the screen-space FacilityEditActionBar
            // (or any registered UI Toolkit panel) — it suppresses starting a world facility
            // drag from a button press. IsDragBlockedByButton is the legacy equivalent from the
            // old world-space radial UI; kept here harmlessly (nothing sets it now) so the guard
            // still reads it. The action bar sits far from the facility, so a bar press is also
            // outside the edit circle below — overUI is the robust, position-independent guard.
            bool dragBlocked = interaction != null && interaction.IsDragBlockedByButton.Value;
            Vector2 editCircleCenter = facilityEditState != null
                ? facilityEditState.EditCircleCenter.Value
                : Vector2.zero;
            float editCircleRadius = facilityEditState != null
                ? facilityEditState.EditCircleRadius.Value
                : 0f;

            if ((pressedThisFrame || (!isDragging && isHeld)) && !dragBlocked && !overUI)
            {
                UnityEngine.Camera cam = MainCamera;
                if (cam != null)
                {
                    Vector2 worldPos2D = cam.ScreenToWorldPoint(mouseScreenPos);
                    float distSq = (worldPos2D - editCircleCenter).sqrMagnitude;
                    if (distSq <= editCircleRadius * editCircleRadius)
                    {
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
                    Vector2 worldPos2D = cam.ScreenToWorldPoint(mouseScreenPos);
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
