namespace FS1.Network.Backends
{
    /// <summary>
    /// Authentication request for the Steam login flow.
    /// </summary>
    /// <remarks>
    /// Carries no fields: the SteamID/identity is resolved by the backend
    /// (via ISteamIdProvider) at authentication time rather than supplied by the caller,
    /// so the request only needs to select the Steam branch of the discriminated union. The
    /// empty positional form keeps value equality semantics consistent with the
    /// other request records.
    /// </remarks>
    public sealed record SteamAuthRequest() : IAuthRequest;
}
