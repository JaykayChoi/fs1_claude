using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Tilemaps;
using FS1.Game.Player;
using FS1.Game.World.Homestead;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console
{
    /// <summary>
    /// Shared scene-lookup utilities used by per-command classes. Internal so
    /// the surface stays inside the console namespace.
    /// </summary>
    internal static class ConsoleCommandHelpers
    {
        public static PlayerController FindPlayer()
        {
            return Object.FindAnyObjectByType<PlayerController>();
        }

        public static Tilemap GetQvColliderTilemap()
        {
            var tb = Object.FindAnyObjectByType<TilemapBuilder>();
            return tb != null ? tb.ColliderTilemap : null;
        }

        public static Grid GetActiveGrid(Tilemap qvTilemap)
        {
            return qvTilemap != null ? qvTilemap.GetComponentInParent<Grid>() : null;
        }

        public static bool IsBlockedAt(int x, int y, Tilemap qvTilemap)
        {
            return qvTilemap != null && qvTilemap.HasTile(new Vector3Int(x, y, 0));
        }

        public static void SetPlayerInputEnabled(bool enabled)
        {
            PlayerController player = FindPlayer();
            if (player == null)
            {
                return;
            }

            player.IsMovementBlocked = !enabled;

            var playerInput = player.GetComponent<PlayerInput>();
            if (playerInput != null)
            {
                if (enabled)
                {
                    playerInput.ActivateInput();
                }
                else
                {
                    playerInput.DeactivateInput();
                }
            }
        }
    }
}
#endif
