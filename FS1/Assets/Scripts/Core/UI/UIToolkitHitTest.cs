using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// RuntimePanelUtils.ScreenToPanel carries an obsolete tag but remains the supported
// API for screen→panel coordinate conversion in UI Toolkit runtime panels.
#pragma warning disable 618

namespace FS1.Core.UI
{
    /// <summary>
    /// Shared runtime hit-test against registered UI Toolkit documents: answers
    /// "is this screen position over any visible UI Toolkit panel?".
    ///
    /// Gameplay cameras and world-click handlers poll the OS pointer directly via
    /// the Input System, which knows nothing about UI Toolkit (UI Toolkit lives on
    /// its own panel, NOT in the UGUI EventSystem raycast graph). Without this guard
    /// a drag/zoom/click over an open popup or HUD leaks through to the world behind
    /// it. Each scene's camera (<c>CameraFollow</c>, <c>OceanCamera</c>) and the
    /// Homestead facility click handler consult <see cref="IsPointerOverUIToolkit"/>
    /// before acting on a press.
    ///
    /// Documents register themselves via <see cref="RegisterUIDocument"/> /
    /// <see cref="UnregisterUIDocument"/> rather than being discovered with
    /// <c>FindObjectsOfType</c> — that avoids per-frame allocation and scene-order
    /// races. A registered-but-closed popup is harmless: its root is
    /// <c>display:none</c> while closed, so <c>panel.Pick</c> returns nothing for it.
    ///
    /// Lives in <c>FS1.Core.UI</c> (not tied to any one scene) so every consumer can
    /// reach it without depending on a Homestead-specific class.
    /// </summary>
    public static class UIToolkitHitTest
    {
        // UI Toolkit documents registered here are scanned by IsPointerOverUIToolkit.
        private static readonly List<UIDocument> uiDocuments = new();

        // Per-frame memo for IsPointerOverUIToolkit. Every FacilityClickHandler instance (one per
        // placed facility) and both gameplay cameras can query the SAME pointer position within a
        // single frame. The visual tree cannot change between two calls in the same frame, so the
        // last (frame, pos) result is cached and those N same-frame calls collapse to one real
        // hit-test. cachedFrame starts at -1 so the first real frame (0) never hits a stale entry.
        private static int cachedFrame = -1;
        private static Vector2 cachedPos;
        private static bool cachedResult;

        // Reused scratch buffer for the "ui-block" query so the per-call hit-test allocates no
        // List. Main-thread only (Unity UI); cleared and refilled on each use.
        private static readonly List<VisualElement> blockerBuffer = new();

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

        /// <summary>
        /// Returns the first live runtime panel among the registered documents, or null when
        /// none is laid out yet. All UIDocuments share one PanelSettings (one runtime panel),
        /// so any registered document's panel reports the same Screen.safeArea geometry — this
        /// hands SafeAreaDriver a panel to feed SafeArea.GetInsetsInPanelUnits WITHOUT coupling
        /// the driver to a specific View or forcing that View to instantiate early (the driver
        /// no-ops while this is null, e.g. on Bootstrap/Login before any HUD document exists).
        /// Reuses this class's existing document registry rather than a FindObjectsOfType scan.
        /// </summary>
        public static IPanel TryGetLivePanel()
        {
            // Purge destroyed documents defensively — same hygiene as IsPointerOverUIToolkit.
            uiDocuments.RemoveAll(d => d == null);

            foreach (var doc in uiDocuments)
            {
                IPanel panel = doc.rootVisualElement?.panel;
                if (panel != null)
                {
                    return panel;
                }
            }
            return null;
        }

        public static bool IsPointerOverUIToolkit(Vector2 screenPos)
        {
            // Per-frame memo (see cachedFrame): collapse the many same-frame, same-position
            // callers (every FacilityClickHandler + both cameras) to a single real hit-test.
            if (cachedFrame == Time.frameCount && cachedPos == screenPos)
            {
                return cachedResult;
            }

            bool result = ComputePointerOverUIToolkit(screenPos);
            cachedFrame = Time.frameCount;
            cachedPos = screenPos;
            cachedResult = result;
            return result;
        }

        private static bool ComputePointerOverUIToolkit(Vector2 screenPos)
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
                // whose class list contains at least one non-"unity-" entry. Manual foreach
                // rather than LINQ .Any so the hit-test allocates no delegate/enumerator closure.
                for (VisualElement cursor = picked; cursor != null; cursor = cursor.parent)
                {
                    foreach (string cls in cursor.GetClasses())
                    {
                        if (!cls.StartsWith("unity-"))
                        {
                            return true;
                        }
                    }
                }

                // Also check explicit "ui-block" overlay elements that cover world areas
                // (e.g. the bottom tray panel background). Fill the reused buffer instead of
                // allocating a fresh List per call.
                blockerBuffer.Clear();
                root.Query<VisualElement>(className: "ui-block").ToList(blockerBuffer);
                foreach (VisualElement blocker in blockerBuffer)
                {
                    if (blocker.worldBound.Contains(panelPos))
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }
}
