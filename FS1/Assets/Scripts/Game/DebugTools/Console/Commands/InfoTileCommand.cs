using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;
using FS1.Cms;
using FS1.Core.Navigation;
using FS1.Core.Ocean;
using FS1.Game.Ocean;
using FS1.Game.Player;
using FS1.Game.World;
using FS1.Game.World.Homestead;
using UnityObject = UnityEngine.Object;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    /// <summary>
    /// Scene-aware tile inspector. Branches on the active scene name:
    /// OceanScene → reports ship tile + nearest port; otherwise (Homestead)
    /// → reports player foot cell + neighbor blocked map.
    /// </summary>
    public sealed class InfoTileCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        public string Name => "infotile";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "infotile";
        public string Description => "Show current tile info";
        public SceneScope Scope => SceneScope.Homestead | SceneScope.Ocean;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            if (SceneManager.GetActiveScene().name == SceneNames.Ocean)
            {
                var oceanManager = UnityObject.FindAnyObjectByType<OceanSceneManager>();
                if (oceanManager != null)
                {
                    ExecuteOcean(oceanManager, ctx);
                    return UniTask.CompletedTask;
                }
            }
            ExecuteHomestead(ctx);
            return UniTask.CompletedTask;
        }

        private static void ExecuteHomestead(ConsoleCommandContext ctx)
        {
            PlayerController player = ConsoleCommandHelpers.FindPlayer();
            if (player == null)
            {
                ctx.Log("Player not found.");
                return;
            }

            // Foot (collider center) drives physics; transform.position is the
            // sprite anchor and would mislead the diagnostic.
            var col = player.GetComponent<CircleCollider2D>();
            Vector3 pos = player.transform.position
                + (col != null ? (Vector3)col.offset : Vector3.zero);

            var qvTilemap = ConsoleCommandHelpers.GetQvColliderTilemap();
            Grid grid = ConsoleCommandHelpers.GetActiveGrid(qvTilemap);

            Vector3Int cell = grid != null
                ? grid.WorldToCell(pos)
                : new Vector3Int(
                    Mathf.FloorToInt(pos.x),
                    Mathf.FloorToInt(pos.y),
                    0);
            int tx = cell.x;
            int ty = cell.y;

            string tileIdStr = string.Empty;
            var ruleBuilder = UnityObject
                .FindAnyObjectByType<SettlementRuleBasedTileMapBuilder>();
            if (ruleBuilder != null)
            {
                try
                {
                    int tileId = ruleBuilder.GetTileId(tx, ty);
                    tileIdStr = $" tileId={tileId}";
                }
                catch
                {
                    tileIdStr = " tileId=OOB";
                }
            }

            string info = $"Foot ({pos.x:F2},{pos.y:F2}) Tile ({tx}, {ty}){tileIdStr}";
            info += $" | blocked={ConsoleCommandHelpers.IsBlockedAt(tx, ty, qvTilemap)}"
                + $" N={ConsoleCommandHelpers.IsBlockedAt(tx, ty + 1, qvTilemap)}"
                + $" S={ConsoleCommandHelpers.IsBlockedAt(tx, ty - 1, qvTilemap)}"
                + $" E={ConsoleCommandHelpers.IsBlockedAt(tx + 1, ty, qvTilemap)}"
                + $" W={ConsoleCommandHelpers.IsBlockedAt(tx - 1, ty, qvTilemap)}";
            ctx.Log(info);

            ShowFootCellOnGrid(grid, cell);
        }

        private static void ExecuteOcean(OceanSceneManager oceanManager, ConsoleCommandContext ctx)
        {
            var ship = UnityObject.FindAnyObjectByType<ShipController>();
            if (ship == null)
            {
                ctx.Log("ShipController not found.");
                return;
            }

            int tx = Mathf.RoundToInt(ship.Position.x);
            int ty = Mathf.RoundToInt(ship.Position.y);

            string seaStr = "loading";
            if (oceanManager.TilemapData != null)
            {
                seaStr = oceanManager.TilemapData.IsLand(tx, ty) ? "False" : "True";
            }

            string portStr = "none";
            var ports = oceanManager.Ports;
            if (ports != null && ports.Count > 0)
            {
                string nearestName = null;
                float nearestDist = float.MaxValue;
                float halfCols = WorldTilemapData.Columns * 0.5f;

                foreach (CmsPortRow port in ports)
                {
                    float dx = tx - port.PosX;
                    if (dx > halfCols) dx -= WorldTilemapData.Columns;
                    else if (dx < -halfCols) dx += WorldTilemapData.Columns;
                    float dy = ty - port.PosY;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist < nearestDist)
                    {
                        nearestDist = dist;
                        nearestName = port.Name;
                    }
                }

                portStr = $"{nearestName} ({nearestDist:F1} tiles)";
            }

            ctx.Log($"Ship tile ({tx}, {ty}) | sea={seaStr} | nearest port (geometric): {portStr}");
        }

        private static void ShowFootCellOnGrid(Grid grid, Vector3Int cell)
        {
            if (grid == null)
            {
                return;
            }
            ConsoleCommandGridOverlay qv =
                UnityObject.FindFirstObjectByType<ConsoleCommandGridOverlay>();
            if (qv == null)
            {
                return;
            }
            if (!qv.IsActive)
            {
                qv.Draw(grid, 20, cell);
            }
            qv.HighlightCell(cell, new Color(1f, 0f, 0f, 0.6f));
        }
    }
}
#endif
