using FS1.Core.Ocean;
using UnityEngine;

namespace FS1.Game.Ocean.Rendering
{
    public interface IWorldRenderer
    {
        void Init(WorldTilemapData tilemap, Texture2D tileset);
        void Render(Vector2 camTilePos, Vector2 subPixelOffset, int viewW, int viewH, float zoom);
    }
}
