using System.Collections.Generic;
using Cysharp.Threading.Tasks;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    /// <summary>
    /// Pre-refactor: this command was a disabled stub awaiting an
    /// ILobbyClient DI wiring change. The disabled behavior is preserved
    /// verbatim — only the dispatching surface changed.
    /// </summary>
    public sealed class CheatUItemCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        public string Name => "uitem";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "uitem <no>";
        public string Description => "Give unique item (currently disabled)";
        // See CheatItemCommand for the Homestead|Ocean rationale — same
        // server-auth requirement applies when this command is re-enabled.
        public SceneScope Scope => SceneScope.Homestead | SceneScope.Ocean;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            if (args.Length < 2 || !int.TryParse(args[1], out int _))
            {
                ctx.Log($"Usage: {Usage}");
                return UniTask.CompletedTask;
            }
            ctx.Log("[uitem] disabled — ILobbyClient DI wiring required.");
            return UniTask.CompletedTask;
        }
    }
}
#endif
