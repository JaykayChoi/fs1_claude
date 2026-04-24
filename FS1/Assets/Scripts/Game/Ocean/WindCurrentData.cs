using UnityEngine;

namespace FS1.Game.Ocean
{
    /// <summary>
    /// Port of windCurrent.ts — reads windsCurrent.bytes (2700 bytes).
    /// Layout: [0..449] summer wind dir, [450..899] summer wind speed,
    ///         [900..1349] winter dir, [1350..1799] winter speed,
    ///         [1800..2249] current dir, [2250..2699] current speed.
    /// Each sea area covers 72x72 tiles; world divided into 30x15 = 450 areas.
    /// </summary>
    public sealed class WindCurrentData
    {
        private readonly byte[] raw;

        public WindCurrentData(byte[] raw)
        {
            this.raw = raw;
        }

        public int GetSeaArea(Vector2 worldPos)
        {
            int col = Mathf.FloorToInt(worldPos.x / 72f);
            int row = Mathf.FloorToInt(worldPos.y / 72f);
            col = Mathf.Clamp(col, 0, 29);
            row = Mathf.Clamp(row, 0, 14);
            return col + row * 30;
        }

        public (int direction, int speed) GetWind(Vector2 worldPos, bool isSummer)
        {
            int area = GetSeaArea(worldPos);
            int dirIdx = isSummer ? area : area + 900;
            int spdIdx = isSummer ? area + 450 : area + 1350;
            return (raw[dirIdx], raw[spdIdx]);
        }

        public (int direction, int speed) GetCurrent(Vector2 worldPos)
        {
            int area = GetSeaArea(worldPos);
            return (raw[area + 1800], raw[area + 2250]);
        }
    }
}
