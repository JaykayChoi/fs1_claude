#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Game.DebugTools.Console.Features;

namespace FS1.Game.DebugTools.Console.Commands
{
    /// <summary>
    /// <c>producingani</c> — toggles forcing every facility visual into the
    /// production-idle look (smoke + production_idle animator state). Pure
    /// client-side presentation hook for animation QA: server/Store data is
    /// never touched, and toggling off restores the real producing states.
    /// Stateless adapter — the on/off state lives in ProducingAniFeature.
    /// Auto-registered by the reflection scan in
    /// ProjectLifetimeScope.RegisterDebugConsole.
    /// </summary>
    public sealed class ProducingAniCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        private readonly IProducingAniFeature feature;

        public ProducingAniCommand(IProducingAniFeature feature)
        {
            this.feature = feature;
        }

        public string Name => "producingani";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "producingani";
        public string Description =>
            "Toggle forcing all facility visuals into production idle (client-side hook)";
        public SceneScope Scope => SceneScope.Homestead;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            feature.Toggle(ctx.Log);
            return UniTask.CompletedTask;
        }
    }
}
#endif
