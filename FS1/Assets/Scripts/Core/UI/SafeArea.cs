using UnityEngine;
using UnityEngine.UIElements;

namespace FS1.Core.UI
{
    /// <summary>
    /// Reusable display-safe-area helper for UI Toolkit. Converts the device
    /// <see cref="Screen.safeArea"/> (curved-edge / notch insets) into PANEL REFERENCE
    /// UNITS so a UIDocument laid out against a fixed reference resolution
    /// (DefaultPanelSettings 1920x1080, ScaleWithScreenSize) can keep its content out of
    /// the unsafe region. The project does not apply safe area globally (DefaultPanelSettings
    /// is shared by every UIDocument and most UIs are responsive flex layouts); callers opt in
    /// per UI.
    ///
    /// Pure calculator: it registers NO scheduler and owns NO lifecycle, so there is nothing
    /// to leak. Callers decide when to recompute (e.g. on their root's GeometryChangedEvent).
    ///
    /// Two surfaces:
    ///   - <see cref="GetInsetsInPanelUnits"/> — raw insets, for UIs that position content with
    ///     absolute coordinates (e.g. the Prologue overlay shifts its reference point by them).
    ///   - <see cref="ApplyAsPadding"/> — writes the insets as padding on a container, the common
    ///     case for flex-root HUDs (UI_TOOLKIT.md §1: "apply insets to the root VisualElement").
    /// </summary>
    public static class SafeArea
    {
        /// <summary>
        /// Computes the four <see cref="Screen.safeArea"/> insets in panel reference units.
        /// Returns false (and zeros) when the panel is null or not yet laid out, so callers can
        /// defer (e.g. retry on the next GeometryChangedEvent) instead of writing zero insets.
        /// Units: panel reference units (same space as VisualElement.style.left/top/padding).
        /// </summary>
        public static bool GetInsetsInPanelUnits(
            IPanel panel, out float left, out float right, out float top, out float bottom)
        {
            left = 0f;
            right = 0f;
            top = 0f;
            bottom = 0f;

            if (panel == null)
            {
                return false;
            }

            VisualElement visualTree = panel.visualTree;
            float panelW = visualTree.layout.width;
            float panelH = visualTree.layout.height;
            if (float.IsNaN(panelW) || float.IsNaN(panelH) || panelW <= 0f || panelH <= 0f)
            {
                return false;
            }

            float screenW = Screen.width;
            float screenH = Screen.height;
            if (screenW <= 0f || screenH <= 0f)
            {
                return false;
            }

            // Screen.safeArea is a Rect in DEVICE PIXELS, Y-up, origin bottom-left.
            // Convert its two opposite corners to panel space. RuntimePanelUtils.ScreenToPanel
            // does NOT flip Y (screen Y-up, panel Y-down) — flip manually, mirroring the proven
            // pattern in FacilityClickHandler.IsPointerOverUIToolkit. Converting corner POINTS
            // (not scaling each inset by a single factor) is required because ScaleWithScreenSize
            // is not a uniform factor when the device aspect != reference aspect.
            Rect safe = Screen.safeArea;
            Vector2 blRaw = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(safe.xMin, safe.yMin));
            Vector2 trRaw = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(safe.xMax, safe.yMax));

            // Flip Y into panel space (Y-down). After the flip, screen-bottom maps to a large
            // panel Y and screen-top to a small panel Y, so use Min/Max to stay order-agnostic.
            float blPanelY = panelH - blRaw.y;
            float trPanelY = panelH - trRaw.y;

            float safeLeft = Mathf.Min(blRaw.x, trRaw.x);
            float safeRight = Mathf.Max(blRaw.x, trRaw.x);
            float safeTop = Mathf.Min(blPanelY, trPanelY);
            float safeBottom = Mathf.Max(blPanelY, trPanelY);

            // Insets are distances from each panel edge to the safe region, clamped non-negative.
            left = Mathf.Max(0f, safeLeft);
            right = Mathf.Max(0f, panelW - safeRight);
            top = Mathf.Max(0f, safeTop);
            bottom = Mathf.Max(0f, panelH - safeBottom);
            return true;
        }

        /// <summary>
        /// Convenience for flex-root UIs: writes the safe insets as padding on <paramref name="root"/>
        /// so its flow/absolute children resolve inside the safe region. Returns false (and writes
        /// nothing) when the panel is not laid out yet. NOTE: if a caller re-invokes this from a
        /// GeometryChangedEvent it must guard against a relayout loop (compare against the last
        /// applied insets) — changing padding changes geometry, which re-fires the event.
        /// </summary>
        public static bool ApplyAsPadding(VisualElement root, IPanel panel)
        {
            if (root == null)
            {
                return false;
            }

            if (!GetInsetsInPanelUnits(panel, out float l, out float r, out float t, out float b))
            {
                return false;
            }

            root.style.paddingLeft = l;
            root.style.paddingRight = r;
            root.style.paddingTop = t;
            root.style.paddingBottom = b;
            return true;
        }
    }
}
