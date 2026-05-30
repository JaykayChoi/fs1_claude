namespace FS1.Network.Backends
{
    /// <summary>
    /// Marker interface for an authentication request payload.
    /// </summary>
    /// <remarks>
    /// This is a discriminated-request marker: concrete request records
    /// (e.g. <c>DevAuthRequest</c>, <c>SteamAuthRequest</c>) implement it so a
    /// single <c>IAuthBackend.AuthenticateAsync</c> entry point can accept any
    /// request shape and dispatch on the runtime type. The interface is empty
    /// on purpose — it carries no behavior, only identity for the union.
    /// </remarks>
    public interface IAuthRequest
    {
    }
}
