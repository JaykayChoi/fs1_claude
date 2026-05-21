using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Game.DebugTools.Console.Features;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    /// <summary>
    /// Toggles the collision overlay. Stateless adapter — actual GameObject
    /// ownership and scene-change reset live on ICollisionOverlayFeature.
    /// </summary>
    public sealed class CollisionCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        private readonly ICollisionOverlayFeature feature;

        public CollisionCommand(ICollisionOverlayFeature feature)
        {
            this.feature = feature;
        }

        public string Name => "collision";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "collision";
        public string Description => "Toggle blocked tile overlay (red)";
        public SceneScope Scope => SceneScope.Homestead;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            feature.SetEnabled(!feature.IsEnabled, ctx.Log);
            return UniTask.CompletedTask;
        }
    }
}
#endif
