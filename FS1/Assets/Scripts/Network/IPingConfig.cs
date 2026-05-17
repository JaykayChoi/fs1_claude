namespace FS1.Network
{
    // Narrow read-only view of GameConfig consumed by ClientNetworkBootstrap
    // to drive the /ping cadence. Kept separate from the concrete GameConfig
    // so the ping driver cannot accidentally read pushd/chat/etc fields.
    //
    // Named IPingConfig (not INetworkConfig) to avoid colliding with the
    // existing concrete NetworkConfig ScriptableObject (server address /
    // routes), which is a different thing entirely.
    //
    // See GameConfig.cs for the global "no public fields, only narrow
    // interfaces" rule.
    public interface IPingConfig
    {
        // Seconds between client-driven /ping requests. Must stay safely
        // below the server's SessionTimeoutSec or the session will expire
        // mid-cycle. Also bounds GameClock drift (each Pong response
        // re-anchors the server-time diff).
        float PingIntervalSec { get; }
    }
}
