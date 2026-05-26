using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Clients;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    /// <summary>
    /// Create a pending mail via cheat/pendingMail. The mail appears after
    /// the next mail/status call (pending resolution).
    /// Usage: pendingmail &lt;cmsId&gt; [title] [body] [attachment] [expirationSec]
    /// </summary>
    public sealed class CheatPendingMailCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        public string Name => "pendingmail";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "pendingmail <cmsId> [title] [body] [attachment] [expirationSec]";
        public string Description => "Create a pending mail (resolved on next status)";
        public SceneScope Scope => SceneScope.Homestead | SceneScope.Ocean;

        public async UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            if (args.Length < 2 || !int.TryParse(args[1], out int cmsId))
            {
                ctx.Log($"Usage: {Usage}");
                return;
            }

            ILobbyClient client = ctx.LobbyClient;
            if (client == null)
            {
                ctx.Log("[pendingmail] ILobbyClient not injected.");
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

            var resp = await client.ReqCheatPendingMail(
                new MailNo(cmsId), title, body, attachment, expirationSec);
            if (resp.IsSuccess)
            {
                ctx.Log($"pendingmail cmsId={cmsId} inserted (resolve on next mail/status)");
            }
            else
            {
                ctx.Log($"pendingmail cheat failed: HTTP {resp.StatusCode}");
            }
        }
    }
}
#endif
