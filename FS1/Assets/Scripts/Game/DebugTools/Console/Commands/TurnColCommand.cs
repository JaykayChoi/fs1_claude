using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Tilemaps;
using FS1.Game.Player;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    public sealed class TurnColCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        // Toggles passability of a single cell on the QV collider tilemap.
        // The on/off representation is just whether HasTile returns true at
        // that cell, so flipping is "set null" or "set any existing blocker
        // tile asset found in the same tilemap" — we scrape an existing tile
        // to act as the blocker prefab so we don't need an asset reference.
        public string Name => "turncol";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "turncol [x y]";
        public string Description => "Toggle collision at tile (x,y); omit args to use current position";
        public SceneScope Scope => SceneScope.Homestead;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            Tilemap qvTilemap = ConsoleCommandHelpers.GetQvColliderTilemap();
            Grid grid = ConsoleCommandHelpers.GetActiveGrid(qvTilemap);

            int tx;
            int ty;
            if (args.Length >= 3)
            {
                if (!int.TryParse(args[1], out tx) || !int.TryParse(args[2], out ty))
                {
                    ctx.Log($"Usage: {Usage}");
                    return UniTask.CompletedTask;
                }
            }
            else
            {
                PlayerController player = ConsoleCommandHelpers.FindPlayer();
                if (player == null)
                {
                    ctx.Log("Player not found.");
                    return UniTask.CompletedTask;
                }
                var col = player.GetComponent<CircleCollider2D>();
                Vector3 pos = player.transform.position
                    + (col != null ? (Vector3)col.offset : Vector3.zero);
                Vector3Int cell = grid != null
                    ? grid.WorldToCell(pos)
                    : new Vector3Int(
                        Mathf.FloorToInt(pos.x),
                        Mathf.FloorToInt(pos.y),
                        0);
                tx = cell.x;
                ty = cell.y;
            }

            if (qvTilemap == null)
            {
                ctx.Log("turncol: no collider tilemap in current scene.");
                return UniTask.CompletedTask;
            }

            var cellPos = new Vector3Int(tx, ty, 0);
            bool wasBlocked = qvTilemap.HasTile(cellPos);
            if (wasBlocked)
            {
                qvTilemap.SetTile(cellPos, null);
            }
            else
            {
                TileBase blocker = null;
                foreach (var p in qvTilemap.cellBounds.allPositionsWithin)
                {
                    if (qvTilemap.HasTile(p))
                    {
                        blocker = qvTilemap.GetTile(p);
                        break;
                    }
                }
                if (blocker == null)
                {
                    ctx.Log("No blocker tile found in collider tilemap; cannot add.");
                    return UniTask.CompletedTask;
                }
                qvTilemap.SetTile(cellPos, blocker);
            }

            ctx.Log($"turncol ({tx}, {ty}): {(wasBlocked ? "blocked → passable" : "passable → blocked")}");
            return UniTask.CompletedTask;
        }
    }
}
#endif
