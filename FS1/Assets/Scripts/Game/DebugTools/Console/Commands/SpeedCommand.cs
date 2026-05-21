using System.Collections.Generic;
using System.Reflection;
using Cysharp.Threading.Tasks;
using FS1.Game.Player;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    public sealed class SpeedCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        public string Name => "speed";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "speed <value>";
        public string Description => "Set player move speed";
        public SceneScope Scope => SceneScope.Homestead;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            if (args.Length < 2 || !float.TryParse(args[1], out float speed))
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

            FieldInfo field = player.GetType().GetField(
                "moveSpeed",
                BindingFlags.NonPublic | BindingFlags.Instance);

            if (field != null)
            {
                field.SetValue(player, speed);
                ctx.Log($"Player move speed set to {speed}.");
            }
            else
            {
                ctx.Log("Could not find moveSpeed field.");
            }
            return UniTask.CompletedTask;
        }
    }
}
#endif
