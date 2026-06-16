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
All Req methods return `UniTask<NetworkResponse<L2C.T>>` and accept optional `onSuccess` / `onError` callbacks.

## Adding a New Request

### 1. Add Req method to client interface + impl

```csharp
// Network/Clients/ILobbyClient.cs
UniTask<NetworkResponse<L2C.ResponseType>> ReqSomething(
    string param1, int param2,
    Action<L2C.ResponseType> onSuccess = null,
    Action<Proto> onError = null);
```

```csharp
// Network/Clients/LobbyClient.cs (extends NetworkClientBase)
public UniTask<NetworkResponse<L2C.ResponseType>> ReqSomething(
    string param1, int param2,
    Action<L2C.ResponseType> onSuccess = null,
    Action<Proto> onError = null)
{
    var packet = new C2L.RequestType { Field1 = param1, Field2 = param2 };
    string url = config.ServerAddress + NetworkConfig.Routes.RouteName;
    return SendAsync<C2L.RequestType, L2C.ResponseType>(
        url, packet, withSessionHeaders: true,
        onSuccess: data => { onSuccess?.Invoke(data); },
        onError: onError);
}
```

Key points:
- Return type: `UniTask<NetworkResponse<L2C.XxxType>>` — never `Task<>`.
- Method signatures take optional `Action<TRes> onSuccess` / `Action<Proto> onError` callbacks. `CancellationToken` is **not** part of the signature — `SendAsync` does not currently accept one.
- Third positional arg of `SendAsync` is `bool withSessionHeaders` — `true` for authenticated requests, `false` for login/public.
- `SendAsync` (in `NetworkClientBase`) internally invokes `PublishL2CResponse(response.Data)` on success and `HandleError(response, onError)` on failure. Do **not** call `PublishL2CResponse` again from the Req method.
- `HandleError` (inherited) routes by `EErrorHandle` (Toast / Close / Login) and forwards to the per-call `onError` callback.

> **Ports-always**: a new `Req*` on `ILobbyClient` is surfaced to gameplay through its
> domain backend port — add the method to `IXBackend` (`FS1.Backend`) + the
> `RemoteXBackend` adapter (`FS1.Backend.Remote`, which wraps this `Req*`). ViewModels /
> Services / console inject `IXBackend`, never `ILobbyClient` directly. `ILobbyClient`
> stays the transport detail used only by the adapters + infra (and Stores, for
> `OnSessionExpired`). See `CLIENT_RULE.md` §3.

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

Gameplay code (ViewModels / Application Services / console) injects the domain
**backend port** (`IXBackend`), never `ILobbyClient` (ports-always — CLIENT_RULE §3).
The `Req*` call lives inside the `Remote*` adapter; the caller awaits the port:

```csharp
// Adapter (FS1.Backend.Remote) — the ONLY place ILobbyClient is injected.
public sealed class RemoteSomethingBackend : ISomethingBackend
{
    private readonly ILobbyClient lobby;
    public RemoteSomethingBackend(ILobbyClient lobby) { this.lobby = lobby; }

    public UniTask<NetworkResponse<L2C.ResponseType>> DoSomethingAsync(string a, int b)
        => lobby.ReqSomething(a, b);
}

// Caller (ViewModel / Service) — injects the port.
public sealed class SomeViewModel
{
    private readonly ISomethingBackend backend;
    public SomeViewModel(ISomethingBackend backend) { this.backend = backend; }

    public async UniTaskVoid OnButtonClickedAsync()
    {
        var result = await backend.DoSomethingAsync("a", 1);
        if (result.IsSuccess) { /* result.Data */ }
    }

    // Fire-and-forget: response is published to NetworkEventBus and consumed
    // by the relevant Store subscription. Use when the caller doesn't need
    // the immediate return value.
    public void TriggerSomething()
    {
        backend.DoSomethingAsync("a", 1).Forget();
    }
}
```

`async void` is forbidden except on Unity event handler signatures. Use `async UniTaskVoid` and `try { } catch { } finally { }`.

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

## Diff Events — endpoint-agnostic delta publishing

Some L2C responses carry a signed **delta** (an `ItemDiff` and/or a `TrackDiff`) alongside
their primary payload. Rather than have every Store subscribe to each packet type that happens
to carry a delta, `NetworkClientBase` extracts the delta and republishes it as a small internal
client event. Stores subscribe to the ONE event type:

| Event (`FS1.Network`) | Published by | Carries | Consumed by |
|---|---|---|---|
| `ItemDiffEvent` | `NetworkClientBase` when a response has an `ItemDiff` | inventory delta (`List<Item>`) | `ItemStore` |
| `TrackDiffEvent` | `NetworkClientBase` when a response has a `TrackDiff` | `co.TrackDiff` (`PlayTracks` + `MainQuest`) | `TrackStore.HandleTrackDiff` |

These are internal client events, NOT generated packets. `TrackDiffEvent` is symmetric to
`ItemDiffEvent`.

`TrackStore.HandleTrackDiff(TrackDiffEvent)` (subscribed in the ctor, unsubscribed in `Dispose`)
is the single place that applies a track delta: it merges `PlayTracks` key/value and, when the
diff's `MainQuest.No` matches the current quest, updates ONLY the accumulating `Count` (quest
identity and `State` are never changed by a diff — those transition only through accept/reward).
This lets the accumulating quest count advance with no `track/status` re-fetch. A null / no-change
`TrackDiff` (server attaches it only when changed) is skipped.

`TrackStore` is `TrackDiffEvent`'s SOLE subscriber — downstream consumers (quest UI, future
tracking views) do NOT subscribe to `TrackDiffEvent`. After applying the delta (and likewise on a
current-state item/facility change), `TrackStore` recomputes its cached progress and raises its own
`ProgressChanged` (broad: any recompute) / `MainQuestChanged` (narrow: quest identity only) signals,
which consumers subscribe to. The current-state derivation and the two-signal model live in
`CLIENT_RULE.md` Stores (TrackStore aggregator).

**Online + offline share this one path.** Online, the server attaches `TrackDiff` to the
acquisition response (server `genv.ToProtoTrackDiff`); offline, `LocalTrackBackend.ApplyAndPublish`
publishes the SAME `TrackDiffEvent` on `NetworkEventBus` from its own accumulation result. The
Store never knows which mode produced the event — `HandleTrackDiff` is the single client sink.

## Reward Popup — STANDING RULE (server-granted ItemDiff only)

Every acquisition response that should show the 보상 획득 (reward) popup MUST open it from the
**server-granted `ItemDiff`** via `IRewardPresentationService.ShowFromDiff(resp.Data.ItemDiff)`
(`Models/Application/RewardPresentationService.cs`) — never from a client-side guess of what was
granted. Whether a given response shows the popup is NOT decided ad hoc per call site; it is
classified once.

**Single source of truth — do not duplicate the list here.** The authoritative classification of
every L2C response carrying an `ItemDiff` field lives in ONE place:
`FS1/Assets/Scripts/Views/Reward/RewardPopupClassification.cs` (namespace `FS1.Views.Reward`), two
`static readonly HashSet<Type>`:

- `ShowsRewardPopup` — responses whose `ItemDiff` is a player-facing GRANT (opens the popup).
- `NotRewarding` — responses whose `ItemDiff` is a cost / non-celebratory delta (opens nothing).

The reflection guard test `Editor/Diagnostics/RunRewardPopupGuardTests.cs` enumerates all L2C
responses with an `ItemDiff` field and FAILS if any is missing from both sets, in both, or stale.

**Anti-omission contract:** a new L2C response that adds an `ItemDiff` field MUST be added to
exactly one of the two sets, forcing a deliberate "does this grant warrant the reward popup?"
decision — it can never silently skip the popup. When adding such an endpoint, update
`RewardPopupClassification` (the test enforces it); this doc intentionally references that type
rather than restating its membership, so the list and the test cannot drift.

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
