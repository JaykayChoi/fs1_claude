using UnityEngine;

namespace FS1.Game.Ocean
{
    public sealed class FixedSpeedStrategy : IShipSpeedStrategy
    {
        private readonly IOceanConfig config;

        public FixedSpeedStrategy(IOceanConfig config)
        {
            this.config = config;
        }

        public float GetSpeed(Vector2 worldPos, int heading8) => config.OceanFixedSpeed;
    }
}
