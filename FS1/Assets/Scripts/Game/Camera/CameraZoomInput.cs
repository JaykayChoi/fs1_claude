using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

// ═══════════════════════════════════════════════════════════════════════════════
// INPUT SYSTEM PITFALLS — read before touching this file
// (copied verbatim from CameraFollow.cs, the original home of this pinch logic —
//  these traps caused real desktop mouse-drag and zoom-jump bugs)
//
// [1] Touchscreen.current != null does NOT mean the device is a phone.
//     On PC, Unity Input System registers a Touchscreen device (for simulated
//     touch from mouse). Always combine with a press.isPressed count check.
//
// [2] NEVER count active touches by Touchscreen.current.touches.Count or by slot
//     index. touches[0] / touches[1] can hold stale Ended-phase entries for one
//     frame after a finger lifts — iterate by press.isPressed and skip those.
//
// [3] On the first frame two fingers are detected, record the baseline distance and
//     apply ZERO zoom — previousDistance holds a stale value, so applying it would
//     produce a visible jump.
// ═══════════════════════════════════════════════════════════════════════════════

namespace FS1.Game.Camera
{
    /// <summary>
    /// Single source of truth for camera zoom INPUT (mouse wheel + two-finger pinch),
    /// shared by <c>CameraFollow</c> (Homestead, additive orthographic zoom) and
    /// <c>OceanCamera</c> (Ocean, multiplicative zoom-scale). It returns RAW deltas only —
    /// a wheel scroll value and a signed pinch-distance delta — so each consumer keeps its
    /// own zoom model, mapping and clamps. No Unity Camera / orthographic coupling here.
    ///
    /// The per-controller pinch baseline must persist across frames, so callers own a
    /// <see cref="PinchState"/> and pass it by ref.
    /// </summary>
    public static class CameraZoomInput
    {
        /// <summary>
        /// Per-controller pinch carry-over: the baseline-latch and the previous frame's
        /// two-finger distance. One per consumer, passed by ref into <see cref="ReadPinchDelta"/>.
        /// Mirrors the former CameraFollow.isPinching / previousPinchDistance fields.
        /// </summary>
        public struct PinchState
        {
            public bool IsPinching;
            public float PreviousDistance;
        }

        /// <summary>
        /// Raw mouse-wheel scroll Y for this frame. Returns 0 when there is no mouse or no
        /// scroll. The caller maps it: CameraFollow uses the continuous magnitude, OceanCamera
        /// uses only the sign (discrete 1.1/0.9 notch).
        /// </summary>
        public static float ReadWheel()
        {
            if (Mouse.current == null)
            {
                return 0f;
            }

            return Mouse.current.scroll.ReadValue().y;
        }

        /// <summary>
        /// Reads the live two-finger pinch and returns the signed distance delta for this frame
        /// (0 on the baseline frame and whenever fewer than two fingers are actively pressed).
        /// Updates <paramref name="state"/> in place. The caller maps the delta to its own zoom
        /// model. Device read is isolated here; the math is in <see cref="ComputePinchDelta"/>
        /// so it can be unit-tested without an input device.
        /// </summary>
        public static float ReadPinchDelta(ref PinchState state)
        {
            if (!TryGetTwoActiveTouches(out TouchControl a, out TouchControl b))
            {
                // Fewer than two fingers: drop out of pinching so the next two-finger gesture
                // re-baselines instead of applying a stale jump.
                state.IsPinching = false;
                return 0f;
            }

            float currentDistance = Vector2.Distance(
                a.position.ReadValue(), b.position.ReadValue());
            return ComputePinchDelta(ref state, currentDistance);
        }

        /// <summary>
        /// Pure, device-free pinch math (unit-testable). On the baseline frame it latches the
        /// distance and returns 0; afterwards it returns (currentDistance - previousDistance)
        /// and advances the baseline.
        /// </summary>
        public static float ComputePinchDelta(ref PinchState state, float currentDistance)
        {
            if (!state.IsPinching)
            {
                state.IsPinching = true;
                state.PreviousDistance = currentDistance;
                return 0f;
            }

            float delta = currentDistance - state.PreviousDistance;
            state.PreviousDistance = currentDistance;
            return delta;
        }

        /// <summary>
        /// Finds the first two actively-pressed touches by <c>press.isPressed</c> (NOT slot index
        /// — see pitfall [2]). Returns false when there is no touchscreen or fewer than two active
        /// touches. This is the single home of the active-touch scan; CameraFollow's drag path
        /// keeps its own inline scan for now (accepted debt) but can later route through here.
        /// </summary>
        internal static bool TryGetTwoActiveTouches(out TouchControl first, out TouchControl second)
        {
            first = null;
            second = null;

            if (Touchscreen.current == null)
            {
                return false;
            }

            foreach (TouchControl t in Touchscreen.current.touches)
            {
                if (!t.press.isPressed)
                {
                    continue;
                }

                if (first == null)
                {
                    first = t;
                }
                else
                {
                    second = t;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Counts actively-pressed touches by <c>press.isPressed</c>. Exposed so a later pass can
        /// collapse CameraFollow's inline drag-path scan onto this primitive without an API change.
        /// </summary>
        internal static int CountActiveTouches()
        {
            if (Touchscreen.current == null)
            {
                return 0;
            }

            int count = 0;
            foreach (TouchControl t in Touchscreen.current.touches)
            {
                if (t.press.isPressed)
                {
                    count++;
                }
            }

            return count;
        }
    }
}
