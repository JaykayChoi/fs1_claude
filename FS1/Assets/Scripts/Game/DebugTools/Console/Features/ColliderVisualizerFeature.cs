using System;
using UnityEngine;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Features
{
    /// <summary>
    /// Owns the collider-visualizer GameObject + its LineRenderer. Re-shapes
    /// the circle on every Tick to track player movement.
    /// </summary>
    public sealed class ColliderVisualizerFeature
        : IColliderVisualizerFeature, IConsoleSceneObserver, IConsoleTickable
    {
        private const int Segments = 32;

        private GameObject visualizer;

        public bool IsEnabled => visualizer != null;

        public void SetEnabled(bool enabled, Action<string> log)
        {
            if (enabled == IsEnabled)
            {
                return;
            }
            if (enabled)
            {
                Build(log);
            }
            else
            {
                Destroy(log);
            }
        }

        public void OnActiveSceneChanged(string fromSceneName, string toSceneName)
        {
            // Visualizer GO was rooted in the unloaded scene → already destroyed
            // by Unity. Null the ref so the next toggle starts clean.
            visualizer = null;
        }

        public void Tick(float unscaledTime, float unscaledDeltaTime)
        {
            if (visualizer == null)
            {
                return;
            }
            var player = ConsoleCommandHelpers.FindPlayer();
            if (player == null)
            {
                return;
            }
            var col = player.GetComponent<CircleCollider2D>();
            if (col == null)
            {
                return;
            }
            Vector3 center = player.transform.position + (Vector3)col.offset;
            float r = col.radius;
            var lr = visualizer.GetComponent<LineRenderer>();
            if (lr == null)
            {
                return;
            }
            int segments = lr.positionCount;
            for (int i = 0; i < segments; i++)
            {
                float ang = (float)i / segments * Mathf.PI * 2f;
                Vector3 p = center
                    + new Vector3(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r, 0f);
                lr.SetPosition(i, p);
            }
        }

        private void Build(Action<string> log)
        {
            var player = ConsoleCommandHelpers.FindPlayer();
            if (player == null)
            {
                log?.Invoke("Player not found.");
                return;
            }
            var col = player.GetComponent<CircleCollider2D>();
            if (col == null)
            {
                log?.Invoke("CircleCollider2D not found.");
                return;
            }

            visualizer = new GameObject("DebugColliderVisualizer");
            var lr = visualizer.AddComponent<LineRenderer>();
            lr.material = new Material(Shader.Find("Sprites/Default"));
            lr.startColor = new Color(1f, 0f, 0f, 0.9f);
            lr.endColor = new Color(1f, 0f, 0f, 0.9f);
            lr.startWidth = 0.03f;
            lr.endWidth = 0.03f;
            lr.sortingLayerName = "Objects";
            lr.sortingOrder = 10000;
            lr.loop = true;
            lr.positionCount = Segments;
            log?.Invoke("Collider visualizer ON (red circle tracks player feet)");
        }

        private void Destroy(Action<string> log)
        {
            if (visualizer != null)
            {
                UnityEngine.Object.Destroy(visualizer);
            }
            visualizer = null;
            log?.Invoke("Collider visualizer OFF");
        }
    }
}
#endif
