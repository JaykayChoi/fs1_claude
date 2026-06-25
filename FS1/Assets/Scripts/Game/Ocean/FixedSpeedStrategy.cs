using UnityEngine;

// Reserved for serverless / localbackend mode. Not referenced by production
// runtime — fleet speed is sourced from co.fleet.speed off the wire and
// applied via ShipController.SetSpeed in OceanSceneManager. See REVIEW
// note in IOceanConfig.cs.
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
