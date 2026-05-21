using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Clients;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    public sealed class CheatItemCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        public string Name => "item";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "item <no> <amount> [lv]";
        public string Description => "Give stack item";
        // Gameplay scenes only — sending a server cheat from Bootstrap/Login
        // (pre-login) would hit ILobbyClient before a session exists and
        // produce a useless HTTP error. Hiding it from help in those scenes
        // also matches user expectation.
        public SceneScope Scope => SceneScope.Homestead | SceneScope.Ocean;

        public async UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            if (args.Length < 3
                || !int.TryParse(args[1], out int no)
                || !long.TryParse(args[2], out long amount))
            {
                ctx.Log($"Usage: {Usage}");
                return;
            }

            int lv = 0;
            if (args.Length >= 4 && !int.TryParse(args[3], out lv))
            {
                ctx.Log($"Usage: {Usage}");
                return;
            }

            ILobbyClient client = ctx.LobbyClient;
            if (client == null)
            {
                ctx.Log("[item] ILobbyClient not injected.");
                return;
            }

            var resp = await client.ReqCheatItem(new ItemNo(no), amount, lv);
            if (resp.IsSuccess)
            {
                ctx.Log($"item {no} +{amount} (lv {lv}) ok");
            }
            else
            {
                ctx.Log($"item cheat failed: HTTP {resp.StatusCode}");
            }
        }
    }
}
#endif
