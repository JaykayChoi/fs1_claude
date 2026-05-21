using System;
using System.Text;
using UnityEngine;
using UnityEngine.Tilemaps;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Features
{
    /// <summary>
    /// Per-frame foot-position diagnostics. Logs on movement >= 0.05 world
    /// units OR at least once per second (so a stuck character still emits
    /// output). Resets on scene change so a stale PlayerController from the
    /// previous scene isn't tracked silently.
    /// </summary>
    public sealed class PosLogFeature
        : IPosLogFeature, IConsoleSceneObserver, IConsoleTickable
    {
        private bool enabled;
        private Vector3 lastLoggedFootPos;
        private float lastPosLogTime;
        // Stored at enable time so Tick can emit through the same console
        // log sink the user enabled it from. Cleared on disable / scene
        // change to avoid keeping a closure alive on a destroyed scene.
        private Action<string> logSink;

        public bool IsEnabled => enabled;

        public void SetEnabled(bool value, Action<string> log)
        {
            if (value == enabled)
            {
                return;
            }
            enabled = value;
            if (enabled)
            {
                logSink = log;
                lastLoggedFootPos = new Vector3(float.NaN, float.NaN, 0f);
                lastPosLogTime = -999f;
                log?.Invoke("Position logging ON");
            }
            else
            {
                log?.Invoke("Position logging OFF");
                logSink = null;
            }
        }

        public void OnActiveSceneChanged(string fromSceneName, string toSceneName)
        {
            // The previous scene's PlayerController is gone. Continuing to
            // poll across the boundary would log nonsense (or hit a null
            // every frame). Force-disable to make the state transition
            // explicit; user can re-enable in the new scene if desired.
            enabled = false;
            logSink = null;
        }

        public void Tick(float unscaledTime, float unscaledDeltaTime)
        {
            if (!enabled)
            {
                return;
            }
            var player = ConsoleCommandHelpers.FindPlayer();
            if (player == null)
            {
                return;
            }

            Tilemap qvTilemap = ConsoleCommandHelpers.GetQvColliderTilemap();
            Grid grid = ConsoleCommandHelpers.GetActiveGrid(qvTilemap);

            var col = player.GetComponent<CircleCollider2D>();
            Vector3 transformPos = player.transform.position;
            Vector3 footPos = transformPos
                + (col != null ? (Vector3)col.offset : Vector3.zero);
            float radius = col != null ? col.radius : 0f;

            Vector3Int cell = grid != null
                ? grid.WorldToCell(footPos)
                : new Vector3Int(
                    Mathf.FloorToInt(footPos.x),
                    Mathf.FloorToInt(footPos.y),
                    0);

            float moveDelta = Vector3.Distance(footPos, lastLoggedFootPos);
            bool moved = moveDelta >= 0.05f;
            bool timeElapsed = unscaledTime - lastPosLogTime >= 1f;
            if (!moved && !timeElapsed)
            {
                return;
            }
            lastLoggedFootPos = footPos;
            lastPosLogTime = unscaledTime;

            // 5x5 cell blocked overlap — catches neighboring cells the
            // character circle might touch but that 9-point sampling would
            // miss.
            var sb = new StringBuilder();
            for (int dy = 2; dy >= -2; dy--)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    bool b = ConsoleCommandHelpers.IsBlockedAt(
                        cell.x + dx, cell.y + dy, qvTilemap);
                    sb.Append(b ? "X" : ".");
                }
                sb.Append(' ');
            }
            string overlap = sb.ToString();

            // Physics2D ground truth: what colliders the circle actually
            // touches. Bypasses the passability abstraction.
            var hits = Physics2D.OverlapCircleAll(footPos, radius);
            var hitSb = new StringBuilder();
            foreach (var h in hits)
            {
                if (h.gameObject == player.gameObject)
                {
                    continue;
                }
                hitSb.Append($" [{h.gameObject.name}:{h.GetType().Name}]");
            }
            string physicsHits = hitSb.Length == 0 ? " (none)" : hitSb.ToString();

            logSink?.Invoke(
                $"foot=({footPos.x:F2},{footPos.y:F2}) r={radius:F2} "
                + $"centerCell=({cell.x},{cell.y}) overlap:{overlap}"
                + $" physics:{physicsHits}");
        }
    }
}
#endif
