using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Backend;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    /// <summary>
    /// Create a direct mail via cheat/mail. The mail appears immediately.
    /// Usage: mail &lt;cmsId&gt; [title] [body] [attachment] [expirationSec]
    ///   expirationSec: 0=no expiry, -1=expire after receive, >0=seconds
    ///   attachment: JSON e.g. [{"No":"1","Amount":"100"}]
    /// </summary>
    public sealed class CheatMailCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        private readonly ICheatBackend cheatBackend;

        public CheatMailCommand(ICheatBackend cheatBackend)
        {
            this.cheatBackend = cheatBackend;
        }

        public string Name => "mail";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "mail <cmsId> [title] [body] [attachment] [expirationSec]";
        public string Description => "Create a direct mail (cheat)";
        public SceneScope Scope => SceneScope.Homestead | SceneScope.Ocean;

        public async UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            if (args.Length < 2 || !int.TryParse(args[1], out int cmsId))
            {
                ctx.Log($"Usage: {Usage}");
                return;
            }

            string title = args.Length >= 3 ? args[2] : "";
            string body = args.Length >= 4 ? args[3] : "";
            string attachment = args.Length >= 5 ? args[4] : "";
            int expirationSec = 0;
            if (args.Length >= 6)
            {
                int.TryParse(args[5], out expirationSec);
            }

            var resp = await cheatBackend.CheatMailAsync(
                new MailNo(cmsId), title, body, attachment, expirationSec);
            if (resp.IsSuccess)
            {
                ctx.Log($"mail cmsId={cmsId} created ok");
            }
            else
            {
                ctx.Log($"mail cheat failed: HTTP {resp.StatusCode}");
            }
        }
    }
}
#endif
