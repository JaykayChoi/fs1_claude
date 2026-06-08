using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Models.Application;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    /// <summary>
    /// Dev console command <c>dialogueui &lt;start&gt; &lt;end&gt;</c> — opens the CMS dialogue
    /// overlay for a Dialogue.No range. Stateless, reflection-auto-registered (no DI edit);
    /// ctor-injects the <see cref="IDialogueService"/> Application Service (never the View, never
    /// IConsoleCommandRegistry). Scoped to Login/Homestead/Ocean — the overlay is a persistent
    /// HUD eager-resolved at boot, so it exists in all three.
    /// </summary>
    public sealed class DialogueUiCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        private readonly IDialogueService dialogueService;

        public DialogueUiCommand(IDialogueService dialogueService)
        {
            this.dialogueService = dialogueService;
        }

        public string Name => "dialogueui";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "dialogueui <start> <end>";
        public string Description => "Open the CMS dialogue overlay for a No range";
        public SceneScope Scope => SceneScope.Login | SceneScope.Homestead | SceneScope.Ocean;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            // args[0] is the command name; the two ints are at [1] and [2] (CheatItemCommand pattern).
            if (args.Length < 3
                || !int.TryParse(args[1], out int start)
                || !int.TryParse(args[2], out int end))
            {
                ctx.Log($"Usage: {Usage}");
                return UniTask.CompletedTask;
            }

            // onClosed logs a single line per the close contract — useful as a manual signal
            // that the overlay closed exactly once for a given range.
            dialogueService.Open(start, end, () => ctx.Log("dialogue closed"));
            return UniTask.CompletedTask;
        }
    }
}
#endif
