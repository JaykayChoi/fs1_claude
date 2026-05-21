using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using FS1.Game.Player;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    public sealed class NoClipCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        public string Name => "noclip";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "noclip";
        public string Description => "Toggle player collision off/on";
        public SceneScope Scope => SceneScope.Homestead;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            PlayerController player = ConsoleCommandHelpers.FindPlayer();
            if (player == null)
            {
                ctx.Log("Player not found.");
                return UniTask.CompletedTask;
            }
            var col = player.GetComponent<CircleCollider2D>();
            if (col == null)
            {
                ctx.Log("Player CircleCollider2D not found.");
                return UniTask.CompletedTask;
            }
            col.enabled = !col.enabled;
            ctx.Log($"NoClip {(col.enabled ? "OFF (collision ON)" : "ON (collision OFF)")}");
            return UniTask.CompletedTask;
        }
    }
}
#endif
