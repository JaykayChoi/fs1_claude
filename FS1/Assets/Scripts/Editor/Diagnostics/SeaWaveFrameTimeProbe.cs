using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor
{
    /// <summary>
    /// Samples editor play-mode frame times to verify the Homestead sea wave
    /// AnimatedTile animation does not introduce per-swap frame spikes.
    /// Fire via unity-cli: menu "FS1/Test/Sea Wave Frame Time Probe" while in
    /// play mode; the result (median / p95 / max in ms) is logged to the
    /// Console after the sampling window. Sampling spans ~5 s, i.e. more than
    /// two full 2 s animation cycles at the default 4 fps tile speed, so every
    /// synchronized mass sprite-swap instant is covered several times.
    /// </summary>
    public static class SeaWaveFrameTimeProbe
    {
        private const float SampleSeconds = 5f;

        // Default tile speed is 4 fps -> one synchronized mass sprite-swap
        // every 0.25 s. Used to correlate spike timing with the swap clock.
        private const float SwapIntervalSeconds = 0.25f;

        private static readonly List<(float time, float deltaMs)> samples =
            new List<(float, float)>();
        private static double startTime;
        private static bool running;

        [MenuItem("FS1/Test/Sea Wave Frame Time Probe")]
        private static void Run()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogError("[SeaWaveProbe] Enter play mode first.");
                return;
            }
            if (running)
            {
                Debug.LogWarning("[SeaWaveProbe] Already sampling.");
                return;
            }

            samples.Clear();
            startTime = EditorApplication.timeSinceStartup;
            running = true;
            EditorApplication.update += Sample;
            Debug.Log($"[SeaWaveProbe] Sampling frame times for {SampleSeconds} s...");
        }

        private static void Sample()
        {
            samples.Add((Time.unscaledTime, Time.unscaledDeltaTime * 1000f));
            if (EditorApplication.timeSinceStartup - startTime < SampleSeconds)
            {
                return;
            }

            EditorApplication.update -= Sample;
            running = false;

            // First frame after hookup can carry editor overhead — drop it.
            List<(float time, float deltaMs)> kept = samples.Skip(1).ToList();
            if (kept.Count == 0)
            {
                Debug.LogError("[SeaWaveProbe] No samples collected.");
                return;
            }

            List<float> sorted = kept.Select(s => s.deltaMs).OrderBy(v => v).ToList();
            float median = sorted[sorted.Count / 2];
            float p95 = sorted[(int)(sorted.Count * 0.95f)];
            float max = sorted[sorted.Count - 1];
            Debug.Log(
                $"[SeaWaveProbe] frames={sorted.Count} median={median:F2}ms " +
                $"p95={p95:F2}ms max={max:F2}ms spike(max-median)={max - median:F2}ms");

            // Attribution: if spikes are caused by the synchronized tile swap,
            // the slowest frames cluster at the same phase of the 0.25 s swap
            // clock. Uniformly scattered phases mean editor/GC noise instead.
            IEnumerable<string> top = kept
                .OrderByDescending(s => s.deltaMs)
                .Take(10)
                .Select(s => $"{s.deltaMs:F1}ms@phase{s.time % SwapIntervalSeconds:F3}");
            Debug.Log($"[SeaWaveProbe] top10 (deltaMs@phase-of-swap-clock): {string.Join(", ", top)}");
        }
    }
}
