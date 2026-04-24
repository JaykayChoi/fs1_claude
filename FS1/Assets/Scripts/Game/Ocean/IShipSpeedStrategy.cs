using UnityEngine;

namespace FS1.Game.Ocean
{
    public interface IShipSpeedStrategy
    {
        float GetSpeed(Vector2 worldPos, int heading8);
    }
}
