using UnityEngine.UIElements;

namespace FS1.Core.UI
{
    /// <summary>
    /// Shared rotation for the 나침반 loading-spinner. Centralizes the 120°/s spin rate, the
    /// wrap-at-360 advance, and the StyleRotate application that LoadingOverlay,
    /// InputBlockOverlay, and LoginView each previously inlined with their own copy of the rate
    /// constant (the old comments admitted the copy). Each caller keeps its own current-angle
    /// state and passes the frame delta it wants — Time.deltaTime (scaled) or
    /// Time.unscaledDeltaTime (keeps spinning at timeScale == 0, as InputBlockOverlay needs) — so
    /// the scaled/unscaled distinction stays a per-caller choice rather than being baked in here.
    /// </summary>
    public static class CompassSpinner
    {
        // Degrees the compass rotates per second. Single definition for every spinner.
        public const float DegreesPerSecond = 120f;

        /// <summary>
        /// Advance <paramref name="angle"/> by DegreesPerSecond × <paramref name="deltaSeconds"/>,
        /// wrap it into [0, 360), apply it to <paramref name="compass"/> as a rotation, and return
        /// the new angle for the caller to store. A null <paramref name="compass"/> is ignored (the
        /// returned angle still advances).
        /// </summary>
        public static float Advance(float angle, VisualElement compass, float deltaSeconds)
        {
            angle += DegreesPerSecond * deltaSeconds;
            if (angle >= 360f)
            {
                angle -= 360f;
            }

            if (compass != null)
            {
                compass.style.rotate = new StyleRotate(new Rotate(angle));
            }

            return angle;
        }
    }
}
