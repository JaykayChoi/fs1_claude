using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend
{
    // Domain port for the 여관(inn) crew-hire feature: the port-store boot loader
    // (port/status), the per-port inn snapshot (crew/port_status), and the hire
    // mutation (crew/hire). Gameplay (PortHud / InnPopup) injects THIS, never
    // ILobbyClient directly (ports-always — CLIENT_RULE §3). RemotePortBackend
    // wraps ILobbyClient online; LocalPortBackend is the localbackend authority.
    // Signatures mirror ILobbyClient 1:1 (carry NetworkResponse / Proto).
    public interface IPortBackend
    {
        // port/status — boot loader; warms the go server (or localbackend) port store. Empty
        // response. Called in the post-login status sweep before track/status.
        UniTask<NetworkResponse<PortStatus>> ReqPortStatusAsync(
            Action<PortStatus> onSuccess = null,
            Action<Proto> onError = null);

        // crew/port_status — fetch one port's inn snapshot (hireable crews + the
        // inn_updated_sec the client uses for expiry checks).
        UniTask<NetworkResponse<CrewPortStatus>> ReqCrewPortStatusAsync(
            PortNo portNo,
            Action<CrewPortStatus> onSuccess = null,
            Action<Proto> onError = null);

        // crew/hire — hire one crew from the inn. The response's granted crew +
        // item_diff route to CrewStore / ItemStore via NetworkClientBase events.
        UniTask<NetworkResponse<CrewHire>> ReqCrewHireAsync(
            PortNo portNo, CrewNo crewNo,
            Action<CrewHire> onSuccess = null,
            Action<Proto> onError = null);
    }
}
