#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Game.DebugTools.Console.Features;

namespace FS1.Game.DebugTools.Console.Commands
{
    /// <summary>
    /// Toggles the player-collider visualizer (red circle). Stateless adapter
    /// — actual GameObject + per-frame tracking live on
    /// IColliderVisualizerFeature.
    /// </summary>
    public sealed class ColVisCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        private readonly IColliderVisualizerFeature feature;

        public ColVisCommand(IColliderVisualizerFeature feature)
        {
            this.feature = feature;
        }

        public string Name => "colvis";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "colvis";
        public string Description => "Toggle red circle visualizing player collider";
        public SceneScope Scope => SceneScope.Homestead;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            feature.SetEnabled(!feature.IsEnabled, ctx.Log);
            return UniTask.CompletedTask;
        }
    }
}
#endif
