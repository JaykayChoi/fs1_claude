using System;
using System.Collections.Generic;
using System.Globalization;
using Cysharp.Threading.Tasks;
using FS1.Game.DebugTools.Console.Features;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    /// <summary>
    /// <c>shipani [depart] [seconds]</c> — plays a dock-ship cinematic at the dock
    /// (DefaultFacility no 3): the arrival slide-in by default, or the departure slide-out
    /// when the first token is <c>depart</c>. Stateless adapter; all scene-bound work lives in
    /// <see cref="IShipAnimationFeature"/> (CONSOLE_COMMAND.md stateful-command split).
    /// Auto-registered by the reflection scan in <c>ProjectLifetimeScope.RegisterDebugConsole</c>.
    /// </summary>
    public sealed class ShipaniCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        // Default slide time when no seconds argument is given ("천천히").
        private const float DefaultDurationSeconds = 20f;

        private readonly IShipAnimationFeature feature;

        public ShipaniCommand(IShipAnimationFeature feature)
        {
            this.feature = feature;
        }

        public string Name => "shipani";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "shipani [depart] [seconds]";
        public string Description => "Play the ship arrival (or 'depart') animation at the dock (DefaultFacility no 3)";
        public SceneScope Scope => SceneScope.Homestead;

        public async UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            // args[0] is the command token. An optional "depart" first argument selects the
            // departure cinematic; the (optional) duration is then the next token. So:
            //   shipani            -> arrival, default duration
            //   shipani 8          -> arrival, 8s
            //   shipani depart     -> departure, default duration
            //   shipani depart 8   -> departure, 8s
            bool depart = args.Length > 1
                && string.Equals(args[1], "depart", StringComparison.OrdinalIgnoreCase);
            int durationArgIndex = depart ? 2 : 1;

            float duration = DefaultDurationSeconds;
            if (args.Length > durationArgIndex
                && float.TryParse(
                    args[durationArgIndex], NumberStyles.Float, CultureInfo.InvariantCulture,
                    out float parsed)
                && parsed > 0f)
            {
                duration = parsed;
            }

            if (depart)
            {
                await feature.PlayDepartureAsync(duration, ctx.Log);
            }
            else
            {
                await feature.PlayAsync(duration, ctx.Log);
            }
        }
    }
}
#endif
