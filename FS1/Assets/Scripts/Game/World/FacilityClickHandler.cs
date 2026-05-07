using System;
using System.Collections.Generic;
using System.Linq;
using FS1.Cms;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

#pragma warning disable 618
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

        /// <summary>World-space radius of the edit circle. Drag starts when mouse is within this radius.</summary>
        public static float EditCircleRadius;

        /// <summary>Set by FacilityEditCircularUI each frame when the pointer is over one of the action buttons.</summary>
        public static bool IsDragBlockedByButton;

        /// <summary>Set by MainView while the pointer is held down over the BuildCatalog ScrollView. Prevents camera drag from starting.</summary>
        public static bool IsPointerDownOnBuildCatalog;

        /// <summary>Frame number when an edit circular UI button was pressed. Compared against Time.frameCount to block facility clicks on the same frame.</summary>
        public static int EditButtonPressedFrame = -1;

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
            foreach (var doc in uiDocuments)
            {
                if (doc == null) continue;
                var root = doc.rootVisualElement;
                if (root?.panel == null) continue;
                // worldBound uses Y-down panel space; screen coords are Y-up.
                // RuntimePanelUtils.ScreenToPanel does not flip Y, so we do it manually.
                var rawPos = RuntimePanelUtils.ScreenToPanel(root.panel, screenPos);
                float panelH = root.panel.visualTree.layout.height;
                var panelPos = new Vector2(rawPos.x, panelH - rawPos.y);
                var picked = root.panel.Pick(panelPos);
                // Ignore Unity-internal elements (e.g. ScrollView content containers).
                // Only block on elements that have at least one game-defined class.
                if (picked != null && picked.GetClasses().Any(c => !c.StartsWith("unity-")))
                    return true;
                foreach (VisualElement blocker in root.Query<VisualElement>(className: "ui-block").ToList())
                {
                    if (blocker.worldBound.Contains(panelPos)) return true;
                }
            }
            return false;
        }

        private FacilityId facilityId;
        private SpriteRenderer sr;
        private Grid grid;

        private bool isPressed;
        private float pressStartTime;
        private bool longPressTriggered;
        private bool isDragging;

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
            if (Mouse.current == null)
            {
                return;
            }

            bool pressedThisFrame = Mouse.current.leftButton.wasPressedThisFrame;
            bool releasedThisFrame = Mouse.current.leftButton.wasReleasedThisFrame;
            bool isHeld = Mouse.current.leftButton.isPressed;
            Vector2 mouseScreenPos = Mouse.current.position.ReadValue();
            bool overUI = IsPointerOverUIToolkit(mouseScreenPos)
                || (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject());

            if (IsEditModeActive && facilityId.Equals(EditingFacilityId) && grid != null)
            {
                HandleEditModeDrag(pressedThisFrame, releasedThisFrame, isHeld, mouseScreenPos, overUI);
                return;
            }

            if (overUI)
            {
                return;
            }

            if (pressedThisFrame && EditButtonPressedFrame == Time.frameCount)
            {
                return;
            }

            if (pressedThisFrame)
            {
                Vector2 worldPos = UnityEngine.Camera.main.ScreenToWorldPoint(mouseScreenPos);
                if (sr != null && sr.bounds.Contains(new Vector3(worldPos.x, worldPos.y, sr.bounds.center.z)))
                {
                    if (IsBuildCatalogOpen)
                    {
                        longPressTriggered = true;
                        FacilityLongPressed?.Invoke(facilityId);
                        // IsEditModeActive is now true — process drag start for this frame
                        HandleEditModeDrag(pressedThisFrame, releasedThisFrame, isHeld, mouseScreenPos, overUI);
                        return;
                    }

                    isPressed = true;
                    pressStartTime = Time.time;
                    longPressTriggered = false;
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
                if (isPressed && !longPressTriggered && !IsEditModeActive)
                {
                    FacilityClicked?.Invoke(facilityId);
                }
                isPressed = false;
            }
        }

        private void HandleEditModeDrag(
            bool pressedThisFrame, bool releasedThisFrame, bool isHeld,
            Vector2 mouseScreenPos, bool overUI)
        {
            // Start drag on fresh press OR when edit mode activated while button already held.
            // Drag area is the full edit circle, not just the sprite collider.
            // IsDragBlockedByButton is set by FacilityEditCircularUI each frame via
            // RectTransformUtility — reliable without requiring EventSystem configuration.
            if ((pressedThisFrame || (!isDragging && isHeld)) && !IsDragBlockedByButton)
            {
                Vector2 worldPos2D = UnityEngine.Camera.main.ScreenToWorldPoint(mouseScreenPos);
                float distSq = (worldPos2D - EditCircleCenter).sqrMagnitude;
                if (distSq <= EditCircleRadius * EditCircleRadius)
                {
                    isDragging = true;
                    IsDraggingFacility = true;
                }
            }

            // Skip movement on the press frame to prevent immediate jump to click position.
            if (isDragging && isHeld && !pressedThisFrame)
            {
                Vector2 worldPos2D = UnityEngine.Camera.main.ScreenToWorldPoint(mouseScreenPos);
                Vector3Int cellPos = grid.WorldToCell(new Vector3(worldPos2D.x, worldPos2D.y, 0f));
                FacilityDragMoved?.Invoke(cellPos);
            }

            if (releasedThisFrame)
            {
                isDragging = false;
                IsDraggingFacility = false;
            }
        }

        private void OnDisable()
        {
            isPressed = false;
            isDragging = false;
            if (IsEditModeActive && facilityId.Equals(EditingFacilityId))
            {
                IsDraggingFacility = false;
            }
        }
    }
}
#pragma warning restore 618
