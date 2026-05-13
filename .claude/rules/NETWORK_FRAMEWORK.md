---
paths:
  - "FS1/Assets/Scripts/Network/**/*.cs"
  - "FS1/Assets/Scripts/Models/**/*.cs"
---

# Client Network Framework

Unity client network framework implemented in `FS1/Assets/Scripts/Network/`.

## Architecture

- `NetworkClientBase` (abstract, `Network/Core/`) — holds `NetworkSession`, `NetworkEventBus`, `NetworkConfig`. Provides `SendAsync<TReq, TRes>`, `PublishL2CResponse`, `HandleError`, and shared events (`OnSessionExpired`, `OnNetworkError`, `OnServerError`).
- `ILobbyClient` / `LobbyClient` (`Network/Clients/`) — the lobby (C2L) channel. Extends `NetworkClientBase`. **Only DI-injected interface, never resolve `LobbyClient` concrete or a singleton accessor.**
- `HttpTransport` (`Network/Core/HttpTransport.cs`) — UnityWebRequest + Newtonsoft.Json HTTP POST layer (do not modify).
- `NetworkSession` — session state (`X-Secret-Session` header), ping scheduling.
- `NetworkConfig` — server address (default `localhost:9001`), protocol versions, route constants.
- `NetworkEventBus` (DI singleton) — type-based pub/sub used by Stores. Stores `Subscribe<T>` in ctor and `Unsubscribe<T>` in `Dispose` (every Store implements `IDisposable`).
- `ClientNetworkBootstrap` (MonoBehaviour) — drives `lobby.ReqPing()` on Update.

## Communication

HTTP POST + JSON (PascalCase fields via DefaultContractResolver, Newtonsoft.Json `com.unity.nuget.newtonsoft-json` 3.2.1).
All Req methods return `UniTask<NetworkResponse<L2C.T>>` and accept `CancellationToken ct = default`.

## Adding a New Request

### 1. Add Req method to client interface + impl

```csharp
// Network/Clients/ILobbyClient.cs
UniTask<NetworkResponse<L2C.ResponseType>> ReqSomething(
    string param1, int param2, CancellationToken ct = default);
```

```csharp
// Network/Clients/LobbyClient.cs (extends NetworkClientBase)
public async UniTask<NetworkResponse<L2C.ResponseType>> ReqSomething(
    string param1, int param2, CancellationToken ct = default)
{
    var packet = new C2L.RequestType { Field1 = param1, Field2 = param2 };
    string url = config.ServerAddress + NetworkConfig.Routes.RouteName;
    var response = await SendAsync<C2L.RequestType, L2C.ResponseType>(
        url, packet, session.GetSessionHeaders(), ct);
    if (response.IsSuccess) PublishL2CResponse(response.Data);
    else HandleError(response);
    return response;
}
```

Key points:
- Return type: `UniTask<NetworkResponse<L2C.XxxType>>` — never `Task<>`.
- Always accept `CancellationToken ct = default` so callers can cancel on scene leave.
- `session.GetSessionHeaders()` for authenticated requests; omit for login/public.
- `PublishL2CResponse` (inherited from `NetworkClientBase`) publishes to `NetworkEventBus` for Store subscribers — wire all server-state responses through it.
- `HandleError` (inherited) routes by `EErrorHandle` (Toast / Close / Login).

### 2. Add route (if needed)

```csharp
// Network/Core/NetworkConfig.cs
public static class Routes
{
    public const string NewRoute = "/secure/newRoute";
}
```

### 3. Store subscription (if response is cached)

Stores constructor-inject `NetworkEventBus` + `ILobbyClient`, subscribe in ctor, unsubscribe in `Dispose`.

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
}
```

Register in `ProjectLifetimeScope` as singleton:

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
        if (result.IsSuccess) { /* result.Data */ }
    }
}
```

`async void` is forbidden except on Unity event handler signatures. Use `async UniTaskVoid` and `try { } catch (OperationCanceledException) { } catch { } finally { }`.

`ClientNetwork` (legacy singleton) no longer exists. Service-locator-style static access is forbidden — every consumer constructor-injects the interface.

## File Locations

| File | Role |
|---|---|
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
|---|---|
| `FS1.Network.C2L` | Client-to-Lobby request packets (DevLogin, Ping, etc.) |
| `FS1.Network.L2C` | Lobby-to-Client response packets (Login, Pong, etc.) |
| `FS1.Network` | Common types (LoginClient, NetworkResponse) |
| `FS1.Network.Clients` | `ILobbyClient`, `LobbyClient` |
| `FS1.Network.Core` | `NetworkClientBase`, `HttpTransport`, `NetworkSession`, `NetworkConfig`, `NetworkEventBus` |
| `FS1.Network.Errors` | `Proto`, `EErrorCode`, `EErrorHandle` |
| `FS1.Models` | Data stores (AccountStore, ItemStore, FacilityStore, CrewStore) |

## Key Namespace Note

`FS1.Network.Error` is BOTH a class (in `Co_gen.cs`) and a namespace (`Error_gen.cs`). Always use `using FS1.Network.Errors;` and refer to Error types unqualified (`Proto`, `EErrorCode`, `EErrorHandle`).
