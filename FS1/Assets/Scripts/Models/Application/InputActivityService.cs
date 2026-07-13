using UnityEngine;
using UnityEngine.InputSystem;
using VContainer.Unity;

namespace FS1.Models.Application
{
    // Tracks the wall-clock time of the player's last DELIBERATE input, so idle-driven features
    // (the MainQuest guide auto-trigger) can measure inactivity. "Activity" is any pointer/touch
    // press, keyboard key, or scroll wheel — an intentional action. Bare pointer MOVEMENT (a
    // position delta with no button held) is deliberately NOT activity, so hovering the mouse
    // never resets the idle clock. Device reads go through the unified Input System (CLIENT_RULE
    // §13): Pointer/Touchscreen for press (touch-safe), Keyboard for keys, and Mouse ONLY for the
    // scroll wheel (the sanctioned wheel-only exception). Unscaled time so a paused timescale
    // cannot stall the clock.
    public interface IInputActivityService
    {
        // Absolute Time.unscaledTime of the last detected deliberate input.
        float LastActivityTime { get; }

        // Seconds elapsed since the last deliberate input.
        float SecondsSinceLastActivity { get; }
    }

    public sealed class InputActivityService : IInputActivityService, ITickable
    {
        private float lastActivityTime = Time.unscaledTime;

        public float LastActivityTime => lastActivityTime;

        public float SecondsSinceLastActivity => Time.unscaledTime - lastActivityTime;

        public void Tick()
        {
            if (HasActivityThisFrame())
            {
                lastActivityTime = Time.unscaledTime;
            }
        }

        private static bool HasActivityThisFrame()
        {
            // A pointer/touch press covers UITK button clicks, world/facility taps, and any
            // button-held camera drag; any keyboard key covers WASD / click-to-move movement; a
            // scroll delta covers zoom. Every device read is null-guarded with && so that on a
            // mouse-less device (Mobile / Device Simulator) a null device short-circuits to false
            // — critically, `Mouse.current != null && ...` avoids the lifted `(Vector2?)null !=
            // Vector2.zero == true` trap that would otherwise register activity every frame and
            // make the idle clock never advance.
            if (Pointer.current != null && Pointer.current.press.isPressed)
            {
                return true;
            }
            if (Keyboard.current != null && Keyboard.current.anyKey.isPressed)
            {
                return true;
            }
            if (Mouse.current != null && Mouse.current.scroll.ReadValue() != Vector2.zero)
            {
                return true;
            }
            if (Touchscreen.current != null && Touchscreen.current.press.isPressed)
            {
                return true;
            }
            return false;
        }
    }
}
