using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Game.DebugTools.Console.Features;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    /// <summary>
    /// Toggles continuous position logging. Stateless adapter — the polling
    /// loop and its bool/Vector state live on IPosLogFeature, which receives
    /// per-frame ticks via IConsoleTickable.
    /// </summary>
    public sealed class PosLogCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        private readonly IPosLogFeature feature;

        public PosLogCommand(IPosLogFeature feature)
        {
            this.feature = feature;
        }

        public string Name => "poslog";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "poslog";
        public string Description => "Toggle continuous position logging";
        public SceneScope Scope => SceneScope.Homestead;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            feature.SetEnabled(!feature.IsEnabled, ctx.Log);
            return UniTask.CompletedTask;
        }
    }
}
#endif
