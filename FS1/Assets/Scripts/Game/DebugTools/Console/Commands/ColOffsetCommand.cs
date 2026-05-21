using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using FS1.Game.Player;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    public sealed class ColOffsetCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        public string Name => "coloffset";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "coloffset <y>";
        public string Description => "Set player CircleCollider2D Y offset";
        public SceneScope Scope => SceneScope.Homestead;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            if (args.Length < 2 || !float.TryParse(args[1], out float y))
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
            col.offset = new Vector2(0f, y);
            ctx.Log($"Player collider offset set to (0, {y})");
            return UniTask.CompletedTask;
        }
    }
}
#endif
