using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Network.Core;
using FS1.Network.L2C;

namespace FS1.Backend
{
    /// <summary>
    /// Abstraction over the authentication layer. Returns a <see cref="Login"/> —
    /// from the go server in network mode, or synthesized locally in Steam/localbackend mode —
    /// wrapped in a <see cref="NetworkResponse{T}"/> for uniform transport-level handling.
    /// </summary>
    /// <remarks>
    /// Implementations differ in their effect on the global network session, and
    /// callers must account for the asymmetry:
    /// <list type="bullet">
    /// <item><description>
    /// A future <c>RemoteAuthBackend</c> delegates to
    /// <c>LobbyClient.ReqDevLogin</c>, which populates <c>NetworkSession</c> — so
    /// after a successful call the session's <c>IsValid</c> becomes true.
    /// </description></item>
    /// <item><description>
    /// A future <c>LocalAuthBackend</c> does NOT populate <c>NetworkSession</c>, so
    /// in Steam (no-network-capable) mode the session's <c>IsValid</c> stays false.
    /// Any future session-required checks must therefore guard on
    /// <c>BuildMode.Steam</c> rather than assuming a valid session exists after auth.
    /// </description></item>
    /// </list>
    /// Despite that difference, both implementations publish the resulting
    /// <see cref="Login"/> on <c>NetworkEventBus</c> so that <c>AccountStore</c>
    /// subscriptions fire uniformly regardless of which backend handled the request.
    /// </remarks>
    public interface IAuthBackend
    {
        /// <summary>
        /// Authenticates using the supplied discriminated request.
        /// </summary>
        /// <param name="request">
        /// The authentication request; its concrete type selects the auth branch.
        /// </param>
        /// <param name="ct">Token used to cancel the operation.</param>
        /// <returns>The login response (server-provided or locally-synthesized) wrapped for transport-level error handling.</returns>
        /// <exception cref="ArgumentException">
        /// Thrown when an implementation receives an <see cref="IAuthRequest"/> type
        /// it does not handle (e.g. a Steam-only backend given a dev request).
        /// </exception>
        UniTask<NetworkResponse<Login>> AuthenticateAsync(IAuthRequest request, CancellationToken ct);
    }
}
