using System;
using System.Collections.Generic;
using System.Linq;
using FS1.Cms;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

// RuntimePanelUtils.ScreenToPanel carries an obsolete tag but remains the supported
// API for screen→panel coordinate conversion in UI Toolkit runtime panels.
#pragma warning disable 618

// ═══════════════════════════════════════════════════════════════════════════════
// MULTI-INSTANCE STATIC FLAG CONTRACT
//
// There are N FacilityClickHandler instances active at the same time (one per
// placed facility). All N instances run Update() every frame. Static flags that
// are reset by instances must follow strict rules to avoid race conditions:
//
//   IsCameraMovedSincePress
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

namespace FS1.Game.World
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

        /// <summary>Set by FacilityEditController (Scene Binder) when edit mode is active.</summary>
        public static bool IsEditModeActive;

        /// <summary>The facility currently being edited. Set alongside IsEditModeActive.</summary>
        public static FacilityId EditingFacilityId;

        /// <summary>True while the user is dragging the edited facility. Used by CameraFollow to suppress camera pan.</summary>
        public static bool IsDraggingFacility;

        /// <summary>Set by FacilityEditController when the build catalog is open. Causes immediate edit-mode entry on touch.</summary>
        public static bool IsBuildCatalogOpen;

        /// <summary>World-space center of the edit circle. Used for drag area detection.</summary>
        public static Vector2 EditCircleCenter;

        /// <summary>World-space radius of the edit circle. Drag starts when pointer is within this radius.</summary>
        public static float EditCircleRadius;

        /// <summary>Set by FacilityEditCircularUI each frame when the pointer is over one of the action buttons.</summary>
        public static bool IsDragBlockedByButton;

        /// <summary>Set by MainView while the pointer is held down over the BuildCatalog ScrollView. Prevents camera drag from starting.</summary>
        public static bool IsPointerDownOnBuildCatalog;

        /// <summary>Frame number when an edit circular UI button was pressed. Compared against Time.frameCount to block facility clicks on the same frame.</summary>
        public static int EditButtonPressedFrame = -1;

        /// <summary>
        /// Set to true by CameraFollow each time the camera actually moves (delta exceeds
        /// cameraDragThreshold). Set to false ONLY at press-start by the instance that owns
        /// the press. NEVER reset at release.
        ///
        /// Reset rule: resetting at release would cause all N instances to clear the flag
        /// before the pressed instance reads it, defeating the drag-cancel guard entirely.
        /// </summary>
        public static bool IsCameraMovedSincePress;

        /// <summary>
        /// Set to true by PlacementInputBinder every frame while facility placement mode is
        /// active. Suppresses all facility tap and long-press handling to prevent accidental
        /// popup opens while the user is positioning a new facility.
        /// </summary>
        public static bool IsPlacementActive;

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

        private static bool IsPointerOverUIToolkit(Vector2 screenPos)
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

                // Filter out Unity-internal elements (e.g. ScrollView drag containers,
                // content wrappers). Only block on elements that have at least one class
                // defined by game code (i.e. not starting with "unity-").
                if (picked != null && picked.GetClasses().Any(c => !c.StartsWith("unity-")))
                {
                    return true;
                }

                // Also check explicit "ui-block" overlay elements that cover world areas
                // (e.g. the BuildCatalog panel background).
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

        private FacilityId facilityId;
        private SpriteRenderer sr;
        private Grid grid;

        // Cached once in Awake. Camera.main does a FindObjectsOfType scan internally;
        // calling it every frame (N instances × 60fps) would be expensive.
        private UnityEngine.Camera mainCamera;

        private bool isPressed;
        private float pressStartTime;
        private bool longPressTriggered;
        private bool isDragging;

        // Tracks the last grid cell position sent via FacilityDragMoved.
        // FacilityDragMoved is only raised when the cell actually changes, avoiding
        // redundant model updates while the pointer stays within the same cell.
        private Vector3Int lastDragCell;

        private void Awake()
        {
            sr = GetComponentInChildren<SpriteRenderer>();
            mainCamera = UnityEngine.Camera.main;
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
            // This component uses Mouse.current as the unified pointer for both mouse
            // and touch (InputSystem synthesizes mouse events from touch). No separate
            // touch path is needed here; CameraFollow handles the touch-specific logic.
            if (Mouse.current == null)
            {
                return;
            }

            // During placement mode (PlacementInputBinder active), all tap and long-press
            // handling is suppressed. The placement binder has its own confirm logic.
            if (IsPlacementActive)
            {
                return;
            }

            bool pressedThisFrame = Mouse.current.leftButton.wasPressedThisFrame;
            bool releasedThisFrame = Mouse.current.leftButton.wasReleasedThisFrame;
            bool isHeld = Mouse.current.leftButton.isPressed;
            Vector2 mouseScreenPos = Mouse.current.position.ReadValue();
            bool overUI = IsPointerOverUIToolkit(mouseScreenPos)
                || (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject());

            // Edit mode: delegate entirely to HandleEditModeDrag for the facility being edited.
            if (IsEditModeActive && facilityId.Equals(EditingFacilityId) && grid != null)
            {
                HandleEditModeDrag(pressedThisFrame, releasedThisFrame, isHeld, mouseScreenPos, overUI);
                return;
            }

            if (overUI)
            {
                return;
            }

            // When an edit-circle action button was pressed this frame, block the facility
            // click that would otherwise fire on the same frame. EditButtonPressedFrame is
            // set by FacilityEditCircularUI just before invoking the action.
            if (pressedThisFrame && EditButtonPressedFrame == Time.frameCount)
            {
                return;
            }

            if (pressedThisFrame)
            {
                Vector2 worldPos = mainCamera.ScreenToWorldPoint(mouseScreenPos);
                if (sr != null && sr.bounds.Contains(new Vector3(worldPos.x, worldPos.y, sr.bounds.center.z)))
                {
                    if (IsBuildCatalogOpen)
                    {
                        // BuildCatalog is open: a press on a facility triggers long-press
                        // immediately (no hold delay) to enter edit mode right away.
                        longPressTriggered = true;
                        FacilityLongPressed?.Invoke(facilityId);
                        // IsEditModeActive is now true — process drag start for this same frame
                        // so the user can immediately drag without releasing and pressing again.
                        HandleEditModeDrag(pressedThisFrame, releasedThisFrame, isHeld, mouseScreenPos, overUI);
                        return;
                    }

                    isPressed = true;
                    pressStartTime = Time.time;
                    longPressTriggered = false;

                    // ── IsCameraMovedSincePress reset contract ───────────────────────────
                    // Reset here (press-start) and NOWHERE ELSE.
                    //
                    // At release, all N FacilityClickHandler instances run the
                    // releasedThisFrame branch. If we reset the flag there, a non-owning
                    // instance clears it before the owning instance reads it, allowing
                    // FacilityClicked to fire even after a camera drag. Keep the reset
                    // exclusively at press-start where only the matching instance runs it
                    // (because the hit-test above filters out non-hit instances).
                    IsCameraMovedSincePress = false;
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
            // IsEditModeActive is true and must remain so.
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
                // Fire FacilityClicked only when:
                //   - this instance owns the press (isPressed == true)
                //   - long-press did not already fire (would open edit mode instead)
                //   - edit mode is not already active (edit-mode drag released)
                //   - the camera did NOT move since the press started
                //     (IsCameraMovedSincePress prevents popup after a drag that started
                //      on a facility sprite)
                if (isPressed && !longPressTriggered && !IsEditModeActive && !IsCameraMovedSincePress)
                {
                    FacilityClicked?.Invoke(facilityId);
                }
                isPressed = false;

                // IsCameraMovedSincePress is intentionally NOT reset here.
                // See the multi-instance contract at the top of this file.
            }
        }

        private void HandleEditModeDrag(
            bool pressedThisFrame, bool releasedThisFrame, bool isHeld,
            Vector2 mouseScreenPos, bool overUI)
        {
            // Start dragging on fresh press OR when edit mode activated while button is
            // already held (e.g. BuildCatalog open + immediate long-press path above).
            // Drag area is the full edit circle, not just the sprite bounds.
            //
            // IsDragBlockedByButton is set each frame by FacilityEditCircularUI via
            // RectTransformUtility. Suppresses drag when the pointer is over an action button.
            if ((pressedThisFrame || (!isDragging && isHeld)) && !IsDragBlockedByButton)
            {
                Vector2 worldPos2D = mainCamera.ScreenToWorldPoint(mouseScreenPos);
                float distSq = (worldPos2D - EditCircleCenter).sqrMagnitude;
                if (distSq <= EditCircleRadius * EditCircleRadius)
                {
                    isDragging = true;
                    IsDraggingFacility = true;
                }
            }

            // Skip movement on the press frame to prevent an immediate jump:
            // on the frame the button goes down, the pointer hasn't moved yet so
            // WorldToCell would snap the facility to the click position immediately.
            if (isDragging && isHeld && !pressedThisFrame)
            {
                Vector2 worldPos2D = mainCamera.ScreenToWorldPoint(mouseScreenPos);
                Vector3Int cellPos = grid.WorldToCell(new Vector3(worldPos2D.x, worldPos2D.y, 0f));

                // Only raise the event when the cell actually changes — avoids redundant
                // model updates (and their downstream repaint cost) every frame.
                if (cellPos != lastDragCell)
                {
                    lastDragCell = cellPos;
                    FacilityDragMoved?.Invoke(cellPos);
                }
            }

            if (releasedThisFrame)
            {
                isDragging = false;
                IsDraggingFacility = false;
            }
        }

        private void OnDisable()
        {
            // Clean up instance state so a pooled/re-enabled instance starts fresh.
            isPressed = false;
            isDragging = false;

            // Only clear the shared IsDraggingFacility flag when THIS instance owns the
            // active edit drag. If another facility is being dragged, leave the flag alone.
            if (IsEditModeActive && facilityId.Equals(EditingFacilityId))
            {
                IsDraggingFacility = false;
            }
        }
    }
}
#pragma warning restore 618
