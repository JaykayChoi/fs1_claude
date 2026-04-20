---
name: Client Network Framework
description: Unity client network framework architecture - ClientNetwork, HttpTransport, sessions, lobbyd communication
type: project
---

# Client Network Framework

## Client Network Framework (2026-03-30)

Unity client network framework implemented in FS1/Assets/Scripts/Network/.

**Architecture:**
- `ClientNetwork` (MonoBehaviour singleton) - Main API class, equivalent to UJCNet in old Unreal project
- `HttpTransport` (static) - UnityWebRequest + Newtonsoft.Json HTTP POST layer
- `NetworkSession` - Session state (X-Secret-Session header), ping scheduling
- `NetworkConfig` (static) - Server address (default localhost:9001), protocol versions, routes

**Communication Pattern:** HTTP POST + JSON (PascalCase fields via DefaultContractResolver)
**Response Handling:** Req methods return `Task<NetworkResponse<T>>` with optional callback params. Three ways to receive responses:
- await: `var result = await net.ReqDevLogin(account, pw);` — use in async contexts
- callback: `net.ReqDevLogin(account, pw, onSuccess: login => {}, onError: err => {});` — use where async is inconvenient (UI button handlers, etc.)
- Store via event bus: `ClientNetwork.Instance.On<Login>(handler)` — for persistent data storage (e.g. AccountStore). NetworkEventBus auto-publishes on every successful response.
**JSON Serializer:** Newtonsoft.Json (com.unity.nuget.newtonsoft-json 3.2.1) - required because auto-generated protocol classes use C# properties
**API Guide:** `FS1/Assets/Scripts/Network/NETWORK_API_GUIDE.md` - template for adding new requests

**Why:** Go server (lobbyd) uses Gin HTTP + JSON. Old Unreal project used same pattern with UJCNet. Events chosen over Store pattern for Unity simplicity.

**How to apply:** New network requests follow the pattern: create packet from C2L namespace, call HttpTransport.PostAsync, handle response via events. Future servers (etcd, pushd) will use similar pattern.

**Key namespace note:** `FS1.Network.Error` is BOTH a class (in Co_gen.cs) and a namespace (Error_gen.cs). Always use `using FS1.Network.Error;` and refer to Error types unqualified (Proto, EErrorCode, EErrorHandle).
