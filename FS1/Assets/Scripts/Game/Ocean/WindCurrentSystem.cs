using UnityEngine;

namespace FS1.Game.Ocean
{
    /// <summary>
    /// Port of shipSpeed.ts with fixed default ship parameters:
    /// power=20, minimumCrew=10, crew=10, cargo=0, navLevel=5, seamanship=75.
    /// sailType="square" wind factor map (delta 0..4): {1.0, 0.9, 0.7, 0.5, 0.3}.
    /// </summary>
    public sealed class WindCurrentSystem : IShipSpeedStrategy
    {
        private static readonly float[] WindFactors = { 1.0f, 0.9f, 0.7f, 0.5f, 0.3f };

        private readonly WindCurrentData data;
        private readonly bool isSummer;

        public WindCurrentSystem(WindCurrentData data, bool isSummer = true)
        {
            this.data = data;
            this.isSummer = isSummer;
        }

        public float GetSpeed(Vector2 worldPos, int heading8)
        {
            var (windDir, windSpeed) = data.GetWind(worldPos, isSummer);
            int delta = HeadingWindDelta(heading8, windDir);
            float windFactor = WindFactors[Mathf.Min(delta, 4)];
            float propulsion = (20f * windFactor * windSpeed) / 150f;
            return Mathf.Min(30f, propulsion);
        }

        private static int HeadingWindDelta(int d1, int d2)
        {
            int delta = Mathf.Abs(d1 - d2);
            return delta > 4 ? 8 - delta : delta;
        }
    }
}
