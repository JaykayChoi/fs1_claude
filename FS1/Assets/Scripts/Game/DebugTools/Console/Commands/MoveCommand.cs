using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using FS1.Game.Ocean;
using FS1.Game.Player;
using UnityObject = UnityEngine.Object;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    /// <summary>
    /// Teleports the player avatar to a tile. Scene-aware: Homestead moves
    /// the PlayerController transform; Ocean moves the ShipController via its
    /// SetPosition API and cancels any in-flight path so the ship doesn't
    /// immediately walk back toward an old waypoint. Ocean teleport is
    /// visual only — the server-authoritative position will reassert on the
    /// next /fleet/* response, matching the debug-only intent.
    /// </summary>
    public sealed class MoveCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> Aliases_ = new[] { "tp" };

        public string Name => "move";
        public IReadOnlyList<string> Aliases => Aliases_;
        public string Usage => "move <x> <y> / tp <x> <y>";
        public string Description => "Teleport to tile (x, y)";
        public SceneScope Scope => SceneScope.Homestead | SceneScope.Ocean;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            if (args.Length < 3
                || !int.TryParse(args[1], out int x)
                || !int.TryParse(args[2], out int y))
            {
                ctx.Log($"Usage: {Usage}");
                return UniTask.CompletedTask;
            }

            // Bitmask AND, not equality — matches the codebase convention
            // for SceneScope filters (see SceneScope.cs XML doc). Equality
            // would break the moment anyone returns a combined scope from
            // CurrentSceneScope, which the type-system can't prevent.
            if ((ctx.CurrentScope & SceneScope.Ocean) != 0)
            {
                TeleportShip(x, y, ctx);
            }
            else
            {
                TeleportPlayer(x, y, ctx);
            }
            return UniTask.CompletedTask;
        }

        private static void TeleportPlayer(int x, int y, ConsoleCommandContext ctx)
        {
            PlayerController player = ConsoleCommandHelpers.FindPlayer();
            if (player == null)
            {
                ctx.Log("Player not found.");
                return;
            }
            player.transform.position = new Vector3(x + 0.5f, y, 0f);
            ctx.Log($"Teleported to ({x}, {y})");
        }

        private static void TeleportShip(int x, int y, ConsoleCommandContext ctx)
        {
            ShipController ship = UnityObject.FindAnyObjectByType<ShipController>();
            if (ship == null)
            {
                ctx.Log("ShipController not found.");
                return;
            }
            // Cancel any in-flight path first; otherwise the ship would still
            // chase its previous waypoint from the new position.
            ship.SetPath(null);
            ship.SetPosition(new Vector2(x, y));
            // Visual-only teleport — server still believes the ship is at the
            // previous expected_pos. The next /fleet/target or /fleet/path
            // response will reassert the server's position, which may also
            // trigger the divergence-fallback Debug.LogError in
            // OceanSceneManager. Surfacing the warning here so QA seeing that
            // log knows where it came from.
            ctx.Log($"Ship teleported to ({x}, {y}) — visual only; server may resync.");
        }
    }
}
#endif
