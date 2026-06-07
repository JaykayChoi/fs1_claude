using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    public sealed class StorageLevelCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        private readonly ICheatBackend cheatBackend;

        public StorageLevelCommand(ICheatBackend cheatBackend)
        {
            this.cheatBackend = cheatBackend;
        }

        public string Name => "storagelevel";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "storagelevel <level>";
        public string Description => "Force-set the placed storage facility's level";
        // Gameplay scenes only — sending a server cheat from Bootstrap/Login
        // (pre-login) would hit ILobbyClient before a session exists and
        // produce a useless HTTP error. Mirrors CheatItemCommand's scope.
        public SceneScope Scope => SceneScope.Homestead | SceneScope.Ocean;

        public async UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            if (args.Length < 2 || !int.TryParse(args[1], out int level))
            {
                ctx.Log($"Usage: {Usage}");
                return;
            }

            var resp = await cheatBackend.CheatStorageLevelAsync(level);
            if (resp.IsSuccess)
            {
                ctx.Log($"storage level set to {level} ok");
            }
            else
            {
                ctx.Log($"storagelevel cheat failed: HTTP {resp.StatusCode}");
            }
        }
    }
}
#endif
