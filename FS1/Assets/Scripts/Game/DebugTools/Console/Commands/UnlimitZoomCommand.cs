using System.Collections.Generic;
using System.Reflection;
using Cysharp.Threading.Tasks;
using FS1.Game.Camera;
using UnityObject = UnityEngine.Object;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    public sealed class UnlimitZoomCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        public string Name => "unlimitzoom";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "unlimitzoom";
        public string Description => "Remove zoom-out limit";
        public SceneScope Scope => SceneScope.Homestead | SceneScope.Ocean;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            var cam = UnityObject.FindAnyObjectByType<CameraFollow>();
            if (cam == null)
            {
                ctx.Log("CameraFollow not found.");
                return UniTask.CompletedTask;
            }

            // Reflection write — `maxZoom` is a serialized private field on
            // CameraFollow; debug command bypasses the encapsulation
            // intentionally so designers can free-pan during testing.
            FieldInfo field = cam.GetType().GetField(
                "maxZoom",
                BindingFlags.NonPublic | BindingFlags.Instance);

            if (field != null)
            {
                field.SetValue(cam, 200f);
                ctx.Log("Zoom limit removed (maxZoom=200).");
            }
            else
            {
                ctx.Log("Could not find maxZoom field.");
            }
            return UniTask.CompletedTask;
        }
    }
}
#endif
