using System.Collections.Generic;
using System.Globalization;
using Cysharp.Threading.Tasks;
using FS1.Game.DebugTools.Console.Features;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    /// <summary>
    /// <c>shipani [seconds]</c> — plays the ship-arrival cinematic at the dock
    /// (DefaultFacility no 3). Stateless adapter; all scene-bound work lives in
    /// <see cref="IShipAnimationFeature"/> (CONSOLE_COMMAND.md stateful-command
    /// split). Auto-registered by the reflection scan in
    /// <c>ProjectLifetimeScope.RegisterDebugConsole</c>.
    /// </summary>
    public sealed class ShipaniCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        // Default approach time when no argument is given ("천천히").
        private const float DefaultDurationSeconds = 20f;

        private readonly IShipAnimationFeature feature;

        public ShipaniCommand(IShipAnimationFeature feature)
        {
            this.feature = feature;
        }

        public string Name => "shipani";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "shipani [seconds]";
        public string Description => "Play the ship-arrival animation at the dock (DefaultFacility no 3)";
        public SceneScope Scope => SceneScope.Homestead;

        public async UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            // args[0] is the command token; args[1] (optional) is the duration.
            float duration = DefaultDurationSeconds;
            if (args.Length > 1
                && float.TryParse(
                    args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)
                && parsed > 0f)
            {
                duration = parsed;
            }

            await feature.PlayAsync(duration, ctx.Log);
        }
    }
}
#endif
