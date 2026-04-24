namespace FS1.Game.Ocean
{
    public interface IOceanConfig
    {
        OceanSpeedMode OceanSpeedMode { get; }
        float OceanFixedSpeed { get; }
        OceanRendererMode OceanRendererMode { get; }
        bool OceanOnlyCanMoveToPort { get; }
    }
}
