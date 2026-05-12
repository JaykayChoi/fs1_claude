using UnityEngine;
using UnityEngine.Tilemaps;
using VContainer;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Scene Binder for the static Plains tilemap. Holds the 5 Tilemap references
    /// (4 visual + 1 collider) wired in the Inspector and provides passability
    /// queries against the collider tilemap. No procedural generation — content
    /// is authored in the editor.
    /// </summary>
    public sealed class TilemapBuilder : MonoBehaviour
    {
        [SerializeField] private Tilemap groundBase;
        [SerializeField] private Tilemap groundDetail;
        [SerializeField] private Tilemap level1Base;
        [SerializeField] private Tilemap level1Detail;
        [SerializeField] private Tilemap colliderTilemap;

        private IGridCoordinateService grid;

        [Inject]
        public void Construct(IGridCoordinateService grid)
        {
            this.grid = grid;
        }

        public Tilemap ColliderTilemap => colliderTilemap;
        public Tilemap GroundBase => groundBase;
        public Tilemap GroundDetail => groundDetail;
        public Tilemap Level1Base => level1Base;
        public Tilemap Level1Detail => level1Detail;
        public UnityEngine.Grid Grid => colliderTilemap != null
            ? colliderTilemap.GetComponentInParent<UnityEngine.Grid>()
            : null;

        public bool IsPassable(Vector3Int cell)
        {
            return colliderTilemap == null || !colliderTilemap.HasTile(cell);
        }
    }
}
