using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    /// <summary>
    /// Lists every command whose Scope bitmask includes the current scene's
    /// flag. Parameterless constructor — reads the registry from
    /// ConsoleCommandContext.Registry rather than ctor-injecting it (breaks
    /// the otherwise-circular Registry → IEnumerable&lt;IConsoleCommand&gt; →
    /// HelpCommand → Registry resolve cycle that the eager build-callback
    /// Resolve would crash on).
    /// </summary>
    public sealed class HelpCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        public string Name => "help";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "help";
        public string Description => "Show available commands in the current scene.";
        public SceneScope Scope => SceneScope.Any;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            ctx.Log($"=== Console Commands ({ctx.CurrentScope}) ===");
            foreach (IConsoleCommand cmd in
                ctx.Registry.AvailableIn(ctx.CurrentScope).OrderBy(c => c.Name))
            {
                ctx.Log($"{cmd.Usage,-35} - {cmd.Description}");
            }
            return UniTask.CompletedTask;
        }
    }
}
#endif
