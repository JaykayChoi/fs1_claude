using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Game.Player;
using UnityEngine;
using UnityObject = UnityEngine.Object;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    // Toggles the Mari character on/off. Character spawning is DISABLED by default in
    // HomesteadScene (decision deferred — see the commented-out BeginLoad in
    // HomesteadLifetimeScope's build callback); this command is the dev escape hatch.
    // Stateless on purpose: the toggle state IS the GameObject's activeSelf, so there is
    // no scene-bound state to own (CONSOLE_COMMAND stateful-Feature split not needed).
    public sealed class ShowMariCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        public string Name => "showmari";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "showmari";
        public string Description => "Toggle the Mari character (spawn-disabled by default)";
        public SceneScope Scope => SceneScope.Homestead;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            // ConsoleCommandHelpers.FindPlayer uses the active-only lookup — Mari starts
            // DEACTIVATED here, so the inactive-inclusive overload is required.
            PlayerController player = UnityObject.FindAnyObjectByType<PlayerController>(
                FindObjectsInactive.Include);
            if (player == null)
            {
                ctx.Log("No PlayerController in scene.");
                return UniTask.CompletedTask;
            }

            if (player.gameObject.activeSelf)
            {
                player.gameObject.SetActive(false);
                ctx.Log("Mari OFF");
            }
            else
            {
                player.gameObject.SetActive(true);
                // First show must kick the sprite-sheet load the disabled spawn skipped.
                // Idempotent (loadStarted guard); the readiness token it registers on the
                // long-completed gate is inert (keyed set — a late token cannot re-arm it).
                player.BeginLoad();
                ctx.Log("Mari ON");
            }
            return UniTask.CompletedTask;
        }
    }
}
#endif
