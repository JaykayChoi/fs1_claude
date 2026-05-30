using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.Network.L2C;
using FS1.Backend.Dto;

namespace FS1.Backend.Remote
{
    /// <summary>
    /// IAuthBackend implementation for the networked (server-backed) authentication
    /// path. Delegates to <see cref="ILobbyClient.ReqDevLogin"/> and is therefore
    /// only valid for <see cref="DevAuthRequest"/> payloads.
    /// </summary>
    /// <remarks>
    /// This class is a thin pass-through: <see cref="ILobbyClient.ReqDevLogin"/>
    /// already populates <see cref="NetworkSession"/> and publishes the resulting
    /// <see cref="Login"/> on <see cref="NetworkEventBus"/> internally via
    /// <c>NetworkClientBase.SendAsync</c>. Do NOT replicate those side effects here.
    /// </remarks>
    public sealed class RemoteAuthBackend : IAuthBackend
    {
        private readonly ILobbyClient lobby;

        public RemoteAuthBackend(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        /// <summary>
        /// Authenticates using a <see cref="DevAuthRequest"/>.
        /// Throws <see cref="ArgumentException"/> for any other request type.
        /// </summary>
        /// <param name="request">Must be a <see cref="DevAuthRequest"/>.</param>
        /// <param name="ct">Unused — <see cref="ILobbyClient.ReqDevLogin"/> does not
        /// accept a CancellationToken; the parameter is present for interface
        /// consistency with <see cref="IAuthBackend"/>.</param>
        public UniTask<NetworkResponse<Login>> AuthenticateAsync(
            IAuthRequest request, CancellationToken ct)
        {
            if (!(request is DevAuthRequest dev))
            {
                throw new ArgumentException(
                    $"RemoteAuthBackend only handles DevAuthRequest, " +
                    $"got {request?.GetType().Name ?? "null"}.",
                    nameof(request));
            }

            // ReqDevLogin populates NetworkSession and publishes Login on
            // NetworkEventBus internally — no additional side effects needed here.
            return lobby.ReqDevLogin(dev.Account, dev.Password);
        }
    }
}
