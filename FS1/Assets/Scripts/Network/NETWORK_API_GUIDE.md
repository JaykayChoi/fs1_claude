# Network API Guide

## Adding a New Request

### Step 1: Add Req Method to the Client Interface + Impl

Pick the server client interface for the target channel (currently only `ILobbyClient`).
Add the method signature to the interface, then implement in the matching class
(extends `NetworkClientBase`).

```csharp
// FS1/Assets/Scripts/Network/Clients/ILobbyClient.cs
UniTask<NetworkResponse<L2C.ResponseType>> ReqSomething(
    string param1,
    int param2,
    CancellationToken ct = default);
```

```csharp
// FS1/Assets/Scripts/Network/Clients/LobbyClient.cs
public async UniTask<NetworkResponse<L2C.ResponseType>> ReqSomething(
    string param1,
    int param2,
    CancellationToken ct = default)
{
    var packet = new C2L.RequestType
    {
        Field1 = param1,
        Field2 = param2,
    };

    string url = config.ServerAddress + NetworkConfig.Routes.RouteName;
    var response = await SendAsync<C2L.RequestType, L2C.ResponseType>(
        url, packet, session.GetSessionHeaders(), ct);

    if (response.IsSuccess)
    {
        PublishL2CResponse(response.Data);
    }
    else
    {
        HandleError(response);
    }

    return response;
}
```

**Key points:**
- Return type: `UniTask<NetworkResponse<L2C.XxxType>>` — never `Task<>`.
- Always accept `CancellationToken ct = default` so callers can cancel on scene leave.
- `session.GetSessionHeaders()` for authenticated requests; omit for login/public.
- `PublishL2CResponse` (inherited from `NetworkClientBase`) publishes to `NetworkEventBus`
  for Store subscribers — wire all server-state responses through it.
- `HandleError` (inherited) routes by `EErrorHandle` (Toast / Close / Login).

### Step 2 (if needed): Add Route to NetworkConfig.cs

```csharp
public static class Routes
{
    public const string NewRoute = "/secure/newRoute";
}
```

### Step 3 (if Store caches this data): Subscribe via NetworkEventBus

Stores constructor-inject `NetworkEventBus` and `ILobbyClient`, subscribe in ctor,
unsubscribe in `Dispose`.

```csharp
public sealed class SomeStore : ISomeStore, IDisposable
{
    private readonly NetworkEventBus eventBus;
    private readonly ILobbyClient lobby;

    public SomeStore(NetworkEventBus eventBus, ILobbyClient lobby)
    {
        this.eventBus = eventBus;
        this.lobby = lobby;
        eventBus.Subscribe<L2C.ResponseType>(HandleResponse);
        lobby.OnSessionExpired += HandleSessionExpired;
    }

    public void Dispose()
    {
        eventBus.Unsubscribe<L2C.ResponseType>(HandleResponse);
        lobby.OnSessionExpired -= HandleSessionExpired;
    }

    private void HandleResponse(L2C.ResponseType data) { /* save */ }
    private void HandleSessionExpired() { /* clear cache */ }
}
```

Register the Store as a singleton in `ProjectLifetimeScope` so its subscription is
live before the first response arrives:

```csharp
builder.Register<SomeStore>(Lifetime.Singleton).As<ISomeStore>().AsSelf();
```

## Calling a Request

Inject `ILobbyClient` and `await`:

```csharp
public sealed class SomeViewModel
{
    private readonly ILobbyClient lobby;

    public SomeViewModel(ILobbyClient lobby) { this.lobby = lobby; }

    public async UniTaskVoid OnButtonClickedAsync(CancellationToken ct)
    {
        var result = await lobby.ReqSomething("a", 1, ct);
        if (result.IsSuccess)
        {
            // result.Data
        }
    }
}
```

`ClientNetwork` (legacy singleton) no longer exists. Service-locator-style static
access is forbidden — every consumer constructor-injects the interface.

## File Locations

| File | Role |
|------|------|
| `Network/Clients/ILobbyClient.cs` | Lobby Req method declarations |
| `Network/Clients/LobbyClient.cs` | Lobby impl, extends `NetworkClientBase` |
| `Network/Core/NetworkClientBase.cs` | Abstract base — `SendAsync`, `HandleError`, `PublishL2CResponse`, shared events |
| `Network/Core/HttpTransport.cs` | HTTP POST + JSON (do not modify) |
| `Network/Core/NetworkSession.cs` | Session state, ping (do not modify) |
| `Network/Core/NetworkConfig.cs` | Server address, routes |
| `Network/Core/NetworkEventBus.cs` | Type-based pub/sub (do not modify) |
| `Network/ClientNetworkBootstrap.cs` | Ping driver MonoBehaviour |
| `Models/AccountStore.cs` | Login data storage (VContainer singleton) |
| `Network/*_gen.cs` | Auto-generated packets (do not modify) |

## Namespaces

| Namespace | Contains |
|-----------|----------|
| `FS1.Network.C2L` | Client-to-Lobby request packets (DevLogin, Ping, etc.) |
| `FS1.Network.L2C` | Lobby-to-Client response packets (Login, Pong, etc.) |
| `FS1.Network` | Common types (LoginClient, NetworkResponse) |
| `FS1.Network.Clients` | `ILobbyClient`, `LobbyClient` |
| `FS1.Network.Core` | `NetworkClientBase`, `HttpTransport`, `NetworkSession`, `NetworkConfig`, `NetworkEventBus` |
| `FS1.Network.Errors` | Proto, EErrorCode, EErrorHandle |
| `FS1.Models` | Data stores (AccountStore, ItemStore, FacilityStore, CrewStore) |
