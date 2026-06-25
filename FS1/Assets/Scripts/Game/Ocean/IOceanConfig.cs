// OceanSpeedMode + OceanFixedSpeed reserve a serverless / localbackend mode
// (future SQLite-backed local play) and are not referenced by production
// runtime. Server-authoritative fleet movement reads co.fleet.speed off
// the wire instead. Kept here as the surface a future composition root
// flips back to.
//
// REVIEW: 2026-12-01 — if serverless/localbackend mode is not committed by
// this date, schedule a cleanup spec to delete IShipSpeedStrategy,
// FixedSpeedStrategy, WindCurrentSystem, IOceanConfig.OceanFixedSpeed,
// and the unused FleetMovementCalculator overload. Today these are
// preserved as serverless-mode reserves; without that commitment they
// accumulate as dead code.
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
