# Network API Guide

## Adding a New Request

### Step 1: Add Req Method to ClientNetwork.cs

Copy this template and adjust types/fields:

```csharp
public async Task<NetworkResponse<L2C.ResponseType>> ReqSomething(
    string param1,
    int param2,
    Action<L2C.ResponseType> onSuccess = null,
    Action<Proto> onError = null)
{
    var packet = new C2L.RequestType
    {
        Field1 = param1,
        Field2 = param2
    };

    string url = NetworkConfig.Instance.ServerAddress + NetworkConfig.Routes.RouteName;
    var response = await HttpTransport.PostAsync<C2L.RequestType, L2C.ResponseType>(
        url, packet, session.GetSessionHeaders());

    if (response.IsSuccess)
    {
        onSuccess?.Invoke(response.Data);
        eventBus.Publish(response.Data);
    }
    else
    {
        HandleError(response, onError);
    }

    return response;
}
```

**Key points:**
- Return type: `Task<NetworkResponse<L2C.XxxType>>`
- Callback params are always optional (= null)
- `session.GetSessionHeaders()` for authenticated requests, omit for login/public requests
- `eventBus.Publish(response.Data)` always fires on success for Store subscriptions
- `HandleError` is shared - no per-request error handling needed

### Step 2 (if needed): Add Route to NetworkConfig.cs

```csharp
public static class Routes
{
    // Add new route constant
    public const string NewRoute = "/secure/newRoute";
}
```

### Step 3 (if needed): Add Store Subscription

If a Store needs to save this response data:

```csharp
// In the Store's Awake()
ClientNetwork.Instance.On<L2C.ResponseType>(HandleResponse);

private void HandleResponse(L2C.ResponseType data)
{
    // Save data
}

// In the Store's OnDestroy()
ClientNetwork.Instance.Off<L2C.ResponseType>(HandleResponse);
```

## Calling a Request

```csharp
// Option A: await
var result = await ClientNetwork.Instance.ReqSomething("a", 1);
if (result.IsSuccess) { /* result.Data */ }

// Option B: callback (no async needed)
ClientNetwork.Instance.ReqSomething("a", 1,
    onSuccess: data => { /* data */ },
    onError: error => { /* error.Code */ });
```

## File Locations

| File | Role |
|------|------|
| `Network/ClientNetwork.cs` | All Req methods, singleton, event bus |
| `Network/Core/HttpTransport.cs` | HTTP POST + JSON (do not modify) |
| `Network/Core/NetworkSession.cs` | Session state, ping (do not modify) |
| `Network/Core/NetworkConfig.cs` | Server address, routes |
| `Network/Core/NetworkEventBus.cs` | Type-based pub/sub (do not modify) |
| `Network/Store/AccountStore.cs` | Login data storage via event bus |
| `Network/*_gen.cs` | Auto-generated packets (do not modify) |

## Namespaces

| Namespace | Contains |
|-----------|----------|
| `FS1.Network.C2L` | Client-to-Lobby request packets (DevLogin, Ping, etc.) |
| `FS1.Network.L2C` | Lobby-to-Client response packets (Login, Pong, etc.) |
| `FS1.Network` | Common types (LoginClient, Error) |
| `FS1.Network.Error` | Proto, EErrorCode, EErrorHandle |
| `FS1.Network.Core` | Framework internals (HttpTransport, NetworkSession, etc.) |
| `FS1.Network.Store` | Data stores (AccountStore) |

## Error/Namespace Caveat

`FS1.Network.Error` is both a class (in Co_gen.cs) and a namespace (Error_gen.cs). Always:
- Add `using FS1.Network.Error;` to import Proto, EErrorCode, EErrorHandle
- Use unqualified `Error` for the class, `Proto` for the error detail type
- Never write `FS1.Network.Error.Proto` (ambiguous, won't compile)
