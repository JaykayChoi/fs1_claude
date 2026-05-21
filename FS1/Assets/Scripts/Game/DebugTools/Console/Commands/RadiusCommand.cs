using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using FS1.Game.Player;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    public sealed class RadiusCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        public string Name => "radius";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "radius <value>";
        public string Description => "Set player CircleCollider2D radius";
        public SceneScope Scope => SceneScope.Homestead;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            if (args.Length < 2 || !float.TryParse(args[1], out float r))
            {
                ctx.Log($"Usage: {Usage}");
                return UniTask.CompletedTask;
            }
            PlayerController player = ConsoleCommandHelpers.FindPlayer();
            if (player == null)
            {
                ctx.Log("Player not found.");
                return UniTask.CompletedTask;
            }
            var col = player.GetComponent<CircleCollider2D>();
            if (col == null)
            {
                ctx.Log("CircleCollider2D not found.");
                return UniTask.CompletedTask;
            }
            col.radius = r;
            ctx.Log($"Player collider radius set to {r}");
            return UniTask.CompletedTask;
        }
    }
}
#endif
