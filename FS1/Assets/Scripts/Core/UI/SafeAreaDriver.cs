using UnityEngine;
using FS1.Models.Application;
using VContainer.Unity;

namespace FS1.Core.UI
{
    // The single safe-area authority. Exactly one instance (registered as a VContainer
    // ITickable entry point) polls Screen.safeArea + Screen.orientation every frame, diffs
    // against the last sample, and writes the recomputed insets into the shared SafeAreaState.
    // It is the ONLY recompute trigger — the per-document GeometryChangedEvent safe-area
    // callbacks are gone, so this poll is what fixes the same-pixel landscape↔landscape notch
    // flip: that flip moves Screen.safeArea but leaves the panel pixel rect unchanged, so no
    // GeometryChangedEvent fires; only a per-tick poll observes it. Orientation is part of the
    // diff key because a flip between the two landscape orientations can leave Screen.safeArea's
    // numeric Rect momentarily equal while the notch side actually changed.
    //
    // DI_GUIDE §7: no ctor side effects — the ctor only stores its dependency. The panel is
    // resolved lazily inside Tick() via UIToolkitHitTest.TryGetLivePanel(), so the driver
    // no-ops on Bootstrap/Login (no HUD document exists yet) and never forces a HUD View to
    // instantiate early. SafeArea.GetInsetsInPanelUnits itself returns false until the panel is
    // laid out, so an early tick after the panel appears but before layout simply defers.
    public sealed class SafeAreaDriver : IInitializable, ITickable
    {
        private readonly ISafeAreaState safeAreaState;

        // Last sampled inputs, used to skip the (relatively expensive) inset conversion +
        // ReactiveProperty write when nothing changed. Seeded to impossible values so the first
        // successful computation always publishes. hasSample guards the Rect/orientation compare
        // until the first real read lands.
        private Rect lastSafeArea;
        private ScreenOrientation lastOrientation;
        private bool hasSample;

        public SafeAreaDriver(ISafeAreaState safeAreaState)
        {
            this.safeAreaState = safeAreaState;
        }

        public void Initialize()
        {
            // No boot work: the panel does not exist until the first gameplay-scene HUD is
            // created. All polling lives in Tick(). Present so the registration states the
            // entry-point lifecycle intent (mirrors HudInputDriver / the DI_GUIDE pattern).
        }

        public void Tick()
        {
            Rect safeArea = Screen.safeArea;
            ScreenOrientation orientation = Screen.orientation;

            // Diff against the last sample first — the common case is "nothing moved", and we
            // must not re-publish (ReactiveProperty already value-diffs, but skipping the panel
            // lookup + conversion every frame is the cheaper guard).
            if (hasSample && safeArea == lastSafeArea && orientation == lastOrientation)
            {
                return;
            }

            // Resolve the shared runtime panel lazily. Null until a HUD document is live, so the
            // driver harmlessly no-ops on Bootstrap/Login; we do NOT update the last-sample cache
            // in that case so the first real panel still triggers a compute.
            UnityEngine.UIElements.IPanel panel = UIToolkitHitTest.TryGetLivePanel();
            if (panel == null)
            {
                return;
            }

            // GetInsetsInPanelUnits returns false when the panel is not laid out yet (NaN/zero
            // size). Defer without caching so the next tick retries once layout settles.
            if (!SafeArea.GetInsetsInPanelUnits(
                    panel, out float left, out float right, out float top, out float bottom))
            {
                return;
            }

            // Commit the sample only once we have produced a real value, so partial states above
            // (no panel / not laid out) never get cached as "seen".
            lastSafeArea = safeArea;
            lastOrientation = orientation;
            hasSample = true;

            // Pack matching SafeAreaState's documented convention: x=left, y=right, z=top, w=bottom.
            safeAreaState.SetInsets(new Vector4(left, right, top, bottom));
        }
    }
}
