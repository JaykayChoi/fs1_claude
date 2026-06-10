using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using FS1.Game.Player;
using FS1.Game.World.Homestead;
using UnityObject = UnityEngine.Object;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    public sealed class GridCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];
        private const int OverlayRadius = 20;

        public string Name => "grid";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "grid";
        public string Description => "Toggle tile grid overlay";
        public SceneScope Scope => SceneScope.Homestead;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            ConsoleCommandGridOverlay qv =
                UnityObject.FindFirstObjectByType<ConsoleCommandGridOverlay>();
            if (qv == null)
            {
                ctx.Log("No grid overlay helper found in scene.");
                return UniTask.CompletedTask;
            }
            if (qv.IsActive)
            {
                qv.Destroy();
                ctx.Log("Grid overlay OFF");
                return UniTask.CompletedTask;
            }

            Grid grid = UnityObject.FindFirstObjectByType<Grid>();
            if (grid == null)
            {
                ctx.Log("Grid not found in scene.");
                return UniTask.CompletedTask;
            }

            Vector3Int center = Vector3Int.zero;
            PlayerController player = ConsoleCommandHelpers.FindPlayer();
            if (player != null)
            {
                center = grid.WorldToCell(player.transform.position);
            }
            qv.Draw(grid, OverlayRadius, center);
            ctx.Log($"Grid overlay ON (iso, radius={OverlayRadius}, center=({center.x},{center.y}))");
            return UniTask.CompletedTask;
        }
    }
}
#endif
