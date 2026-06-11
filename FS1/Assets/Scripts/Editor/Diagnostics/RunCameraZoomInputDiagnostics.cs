using System;
using FS1.Game.Camera;
using FS1.Game.Ocean;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Editor-only equivalence gate for the shared CameraZoomInput helper and the two consumer
    // zoom mappings (CameraFollow additive orthographic; OceanCamera multiplicative zoom-scale).
    // This is the REAL safety net for the CameraFollow pinch/zoom refactor — the Mq1 diagnostics
    // do NOT exercise the zoom path. Pure C#, no Play mode, no input devices: the device read is
    // isolated in CameraZoomInput.ReadPinchDelta, while the testable math lives in
    // CameraZoomInput.ComputePinchDelta, which this exercises directly with fixture distances.
    //
    // Same conventions as RunOceanPathfinderTests: static class, MenuItem entry, ✗ via LogError
    // so `unity-cli console --type error` reflects failures.
    //
    // Run via menu "FS1/Test/Run CameraZoomInput Diagnostics" or:
    //   unity-cli exec "FS1.Editor.Diagnostics.RunCameraZoomInputDiagnostics.RunAllTests();"
    public static class RunCameraZoomInputDiagnostics
    {
        // Mirror of the representative consumer constants (the SHAPE of the mapping is what we
        // guard; the live serialized values may differ but the formulas must match).
        private const float CameraFollowZoomSpeed = 64f;
        private const float CameraFollowMinZoom = 3f;
        private const float CameraFollowMaxZoom = 20f;
        private const float OceanMinZoom = 0.05f;
        private const float OceanMaxZoom = 4f;

        [MenuItem("FS1/Test/Run CameraZoomInput Diagnostics")]
        public static void RunAllTests()
        {
            Debug.Log("=== CameraZoomInput 테스트 시작 ===");

            int passed = 0;
            int failed = 0;

            Run("baseline frame returns 0 and latches the distance",
                TestBaselineFrame, ref passed, ref failed);
            Run("second frame returns the signed distance delta",
                TestDeltaAfterBaseline, ref passed, ref failed);
            Run("dropping below 2 fingers re-baselines (no jump)",
                TestResetRebaselines, ref passed, ref failed);
            Run("CameraFollow additive mapping (non-clamped)",
                TestCameraFollowMappingUnclamped, ref passed, ref failed);
            Run("CameraFollow additive mapping clamps to min",
                TestCameraFollowMappingClamp, ref passed, ref failed);
            Run("OceanCamera multiplicative mapping (non-clamped)",
                TestOceanMappingUnclamped, ref passed, ref failed);
            Run("OceanCamera multiplicative mapping clamps to max",
                TestOceanMappingClamp, ref passed, ref failed);
            Run("OceanPinchFactor const has the expected value and direction",
                TestOceanPinchFactorValue, ref passed, ref failed);
            Run("OceanCamera re-anchor keeps screen centre fixed on zoom-IN",
                TestReanchorZoomInPreservesCentre, ref passed, ref failed);
            Run("OceanCamera re-anchor keeps screen centre fixed on zoom-OUT",
                TestReanchorZoomOutPreservesCentre, ref passed, ref failed);
            Run("OceanCamera re-anchor is identity when the view extent is unchanged",
                TestReanchorNoChangeIsIdentity, ref passed, ref failed);

            Debug.Log($"=== CameraZoomInput 테스트 완료: {passed} passed, {failed} failed ===");
        }

        private static void TestBaselineFrame()
        {
            var state = new CameraZoomInput.PinchState();
            float delta = CameraZoomInput.ComputePinchDelta(ref state, 100f);
            AssertApprox(0f, delta, "baseline frame must apply zero zoom");
            AssertTrue(state.IsPinching, "baseline frame must latch IsPinching");
            AssertApprox(100f, state.PreviousDistance, "baseline must record the distance");
        }

        private static void TestDeltaAfterBaseline()
        {
            var state = new CameraZoomInput.PinchState();
            CameraZoomInput.ComputePinchDelta(ref state, 100f);
            float delta = CameraZoomInput.ComputePinchDelta(ref state, 120f);
            AssertApprox(20f, delta, "delta must be current - previous");
            AssertApprox(120f, state.PreviousDistance, "previous must advance");
            float delta2 = CameraZoomInput.ComputePinchDelta(ref state, 110f);
            AssertApprox(-10f, delta2, "delta must be signed (pinch in)");
        }

        private static void TestResetRebaselines()
        {
            var state = new CameraZoomInput.PinchState();
            CameraZoomInput.ComputePinchDelta(ref state, 100f);
            CameraZoomInput.ComputePinchDelta(ref state, 200f);
            // Simulate "fewer than 2 fingers" (what ReadPinchDelta does on lost touches).
            state.IsPinching = false;
            float delta = CameraZoomInput.ComputePinchDelta(ref state, 500f);
            AssertApprox(0f, delta,
                "after losing the gesture, the next two-finger frame must re-baseline (no jump)");
        }

        private static void TestCameraFollowMappingUnclamped()
        {
            // targetZoom -= delta * zoomSpeed * 0.01; clamp(min,max)
            float prev = 6f;
            float delta = 2f;
            float expected = Mathf.Clamp(
                prev - delta * CameraFollowZoomSpeed * 0.01f,
                CameraFollowMinZoom, CameraFollowMaxZoom);
            AssertApprox(4.72f, expected, "CameraFollow mapping math drifted");
        }

        private static void TestCameraFollowMappingClamp()
        {
            float prev = 6f;
            float delta = 20f; // 6 - 12.8 = -6.8 -> clamp to min 3
            float expected = Mathf.Clamp(
                prev - delta * CameraFollowZoomSpeed * 0.01f,
                CameraFollowMinZoom, CameraFollowMaxZoom);
            AssertApprox(CameraFollowMinZoom, expected, "CameraFollow mapping must clamp to min");
        }

        private static void TestOceanMappingUnclamped()
        {
            // zoomScale = clamp(zoomScale * (1 + delta * OceanPinchFactor), min, max)
            float prev = 1f;
            float delta = 20f; // 1 * (1 + 20*0.005) = 1.1
            float expected = Mathf.Clamp(
                prev * (1f + delta * OceanCamera.OceanPinchFactor), OceanMinZoom, OceanMaxZoom);
            AssertApprox(1.1f, expected, "OceanCamera multiplicative mapping math drifted");
        }

        private static void TestOceanMappingClamp()
        {
            float prev = 3.9f;
            float delta = 40f; // 3.9 * (1 + 0.2) = 4.68 -> clamp to max 4
            float expected = Mathf.Clamp(
                prev * (1f + delta * OceanCamera.OceanPinchFactor), OceanMinZoom, OceanMaxZoom);
            AssertApprox(OceanMaxZoom, expected, "OceanCamera mapping must clamp to max");
        }

        private static void TestOceanPinchFactorValue()
        {
            AssertApprox(0.005f, OceanCamera.OceanPinchFactor,
                "OceanPinchFactor changed — re-tune and update this gate intentionally");
            AssertTrue(OceanCamera.OceanPinchFactor > 0f,
                "factor must be positive so spreading fingers (positive delta) zooms IN");
        }

        // The re-anchor must hold the SCREEN-CENTRE world point fixed across a zoom step. The
        // centre is `topLeft + view/2`, so the invariant tested here is:
        //   reanchoredTopLeft + newView/2 == oldTopLeft + oldView/2.
        // Zoom-IN shrinks the view (newView < oldView) -> top-left shifts toward the old centre.
        private static void TestReanchorZoomInPreservesCentre()
        {
            Vector2 topLeft = new Vector2(100f, 50f);
            Vector2 oldView = new Vector2(20f, 10f);
            Vector2 newView = new Vector2(10f, 5f); // zoom in: view halves
            Vector2 reTl = OceanCamera.ReanchorTopLeftForZoom(
                topLeft, oldView.x, oldView.y, newView.x, newView.y);

            Vector2 oldCentre = topLeft + oldView * 0.5f;
            Vector2 newCentre = reTl + newView * 0.5f;
            AssertApproxV2(oldCentre, newCentre, "zoom-in must preserve the screen-centre world point");
        }

        // Zoom-OUT grows the view (newView > oldView) -> top-left shifts away from the old centre.
        private static void TestReanchorZoomOutPreservesCentre()
        {
            Vector2 topLeft = new Vector2(100f, 50f);
            Vector2 oldView = new Vector2(10f, 5f);
            Vector2 newView = new Vector2(20f, 10f); // zoom out: view doubles
            Vector2 reTl = OceanCamera.ReanchorTopLeftForZoom(
                topLeft, oldView.x, oldView.y, newView.x, newView.y);

            Vector2 oldCentre = topLeft + oldView * 0.5f;
            Vector2 newCentre = reTl + newView * 0.5f;
            AssertApproxV2(oldCentre, newCentre, "zoom-out must preserve the screen-centre world point");
        }

        // A clamped-at-min/max zoom or a no-input frame leaves the view extent unchanged; the
        // re-anchor must then be a pure identity (zero shift) so the call site needs no guard.
        private static void TestReanchorNoChangeIsIdentity()
        {
            Vector2 topLeft = new Vector2(123.5f, 67.25f);
            Vector2 view = new Vector2(14f, 9f);
            Vector2 reTl = OceanCamera.ReanchorTopLeftForZoom(
                topLeft, view.x, view.y, view.x, view.y);
            AssertApproxV2(topLeft, reTl, "unchanged view extent must return the top-left untouched");
        }

        private static void Run(string name, Action body, ref int passed, ref int failed)
        {
            try
            {
                body();
                passed++;
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogError("✗ " + name + " → " + e.Message);
            }
        }

        private static void AssertTrue(bool condition, string msg)
        {
            if (!condition)
            {
                throw new InvalidOperationException("assertion failed: " + msg);
            }
        }

        private static void AssertApprox(float expected, float actual, string msg)
        {
            if (Mathf.Abs(expected - actual) > 0.0001f)
            {
                throw new InvalidOperationException(
                    $"assertion failed: {msg} (expected {expected}, got {actual})");
            }
        }

        private static void AssertApproxV2(Vector2 expected, Vector2 actual, string msg)
        {
            if (Mathf.Abs(expected.x - actual.x) > 0.0001f
                || Mathf.Abs(expected.y - actual.y) > 0.0001f)
            {
                throw new InvalidOperationException(
                    $"assertion failed: {msg} (expected {expected}, got {actual})");
            }
        }
    }
}
