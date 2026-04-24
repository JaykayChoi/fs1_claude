namespace FS1.Game.Ocean
{
    public interface IOceanConfig
    {
        OceanSpeedMode OceanSpeedMode { get; }
        float OceanFixedSpeed { get; }
        bool OceanOnlyCanMoveToPort { get; }
        float MinZoom { get; }
        float MaxZoom { get; }
    }
}
