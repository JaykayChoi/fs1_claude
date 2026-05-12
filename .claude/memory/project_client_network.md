---
name: Client Network Framework
description: Unity client network framework architecture - ILobbyClient, NetworkClientBase, HttpTransport, sessions, lobbyd communication
type: project
---

# Client Network Framework

Unity client network framework implemented in `FS1/Assets/Scripts/Network/`.

## Architecture

- `NetworkClientBase` (abstract, `Network/Core/`) — holds `NetworkSession`, `NetworkEventBus`, `NetworkConfig`. Provides `SendAsync<TReq, TRes>`, `PublishL2CResponse`, `HandleError`, and shared events (`OnSessionExpired`, `OnNetworkError`, `OnServerError`).
- `ILobbyClient` / `LobbyClient` (`Network/Clients/`) — the lobby (C2L) channel. Extends `NetworkClientBase`. **Only DI-injected interface, never resolve `LobbyClient` concrete or a singleton accessor.**
- `HttpTransport` (`Network/Core/HttpTransport.cs`) — UnityWebRequest + Newtonsoft.Json HTTP POST layer (do not modify).
- `NetworkSession` — session state (`X-Secret-Session` header), ping scheduling.
- `NetworkConfig` (static singleton instance, registered in `ProjectLifetimeScope`) — server address (default `localhost:9001`), protocol versions, route constants.
- `NetworkEventBus` (DI singleton) — type-based pub/sub used by Stores. Stores must `Subscribe<T>` in ctor and `Unsubscribe<T>` in `Dispose` (every Store implements `IDisposable`).
- `ClientNetworkBootstrap` (MonoBehaviour) — drives `lobby.ReqPing()` on Update.

## Communication Pattern

HTTP POST + JSON (PascalCase fields via DefaultContractResolver, Newtonsoft.Json `com.unity.nuget.newtonsoft-json` 3.2.1).
All Req methods return `UniTask<NetworkResponse<L2C.T>>` and accept `CancellationToken ct = default`.

```csharp
public async UniTask<NetworkResponse<L2C.Foo>> ReqFoo(int param, CancellationToken ct = default)
{
    var packet = new C2L.Foo { Param = param };
    string url = config.ServerAddress + NetworkConfig.Routes.Foo;
    var response = await SendAsync<C2L.Foo, L2C.Foo>(url, packet, session.GetSessionHeaders(), ct);
    if (response.IsSuccess) PublishL2CResponse(response.Data); else HandleError(response);
    return response;
}
```

## Calling

```csharp
public sealed class SomeViewModel
{
    private readonly ILobbyClient lobby;
    public SomeViewModel(ILobbyClient lobby) { this.lobby = lobby; }

    public async UniTaskVoid OnClickedAsync(CancellationToken ct)
    {
        var result = await lobby.ReqFoo(42, ct);
        if (result.IsSuccess) { /* result.Data */ }
    }
}
```

`async void` is forbidden except on Unity event handler signatures. Use `async UniTaskVoid` and `try { } catch (OperationCanceledException) { } catch { } finally { }`.

## Store Subscriptions

Stores implement `IDisposable` and own a `NetworkEventBus` + `ILobbyClient` constructor dependency:

```csharp
public sealed class XxxStore : IXxxStore, IDisposable
{
    public XxxStore(NetworkEventBus eventBus, ILobbyClient lobby)
    {
        eventBus.Subscribe<L2C.Xxx>(HandleXxx);
        lobby.OnSessionExpired += HandleSessionExpired;
    }

    public void Dispose()
    {
        eventBus.Unsubscribe<L2C.Xxx>(HandleXxx);
        lobby.OnSessionExpired -= HandleSessionExpired;
    }
}
```

Register Stores as `Lifetime.Singleton` with both interface and self, eager-resolved in `ProjectLifetimeScope.RegisterBuildCallback`.

## Why

Go server (lobbyd) uses Gin HTTP + JSON. Old Unreal project used same pattern with UJCNet. `NetworkClientBase` was extracted from the prior monolithic `ClientNetwork` singleton to allow per-server clients (future `IGatewayClient`, `IPushClient`) without duplicating SendAsync/HandleError plumbing.

## How to Apply

New network requests:
1. Add method to `ILobbyClient` (or the relevant server interface).
2. Implement in `LobbyClient` via inherited `SendAsync` + `PublishL2CResponse` + `HandleError`.
3. If a Store should cache the response, add `eventBus.Subscribe<T>` in the Store ctor and `Unsubscribe<T>` in `Dispose`.
4. Add a route constant to `NetworkConfig.Routes` if needed.

See [NETWORK_API_GUIDE.md](../../FS1/Assets/Scripts/Network/NETWORK_API_GUIDE.md) for the full template.

## Key Namespace Note

`FS1.Network.Error` is BOTH a class (in `Co_gen.cs`) and a namespace (`Error_gen.cs`). Always use `using FS1.Network.Errors;` and refer to Error types unqualified (`Proto`, `EErrorCode`, `EErrorHandle`).
