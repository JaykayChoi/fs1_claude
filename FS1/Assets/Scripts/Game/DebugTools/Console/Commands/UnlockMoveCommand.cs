using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Game.Ocean;
using UnityObject = UnityEngine.Object;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    public sealed class UnlockMoveCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        public string Name => "unlockmove";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "unlockmove";
        public string Description => "Toggle ocean click-to-move (calls fleet/target on click)";
        public SceneScope Scope => SceneScope.Ocean;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            var osm = UnityObject.FindFirstObjectByType<OceanSceneManager>();
            if (osm == null)
            {
                ctx.Log("OceanSceneManager not found (run in OceanScene).");
                return UniTask.CompletedTask;
            }
            osm.IsManualMoveUnlocked = !osm.IsManualMoveUnlocked;
            ctx.Log($"Manual move {(osm.IsManualMoveUnlocked ? "UNLOCKED (clicks call fleet/target)" : "LOCKED")}");
            return UniTask.CompletedTask;
        }
    }
}
#endif
