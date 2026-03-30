# 네트워크 API 가이드

## 새 요청 추가하기

### Step 1: ClientNetwork.cs에 Req 메서드 추가

아래 템플릿을 복사하고 타입/필드를 변경:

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

**핵심 포인트:**
- 반환 타입: `Task<NetworkResponse<L2C.XxxType>>`
- 콜백 파라미터는 항상 선택사항 (= null)
- 인증 필요한 요청은 `session.GetSessionHeaders()`, 로그인/공개 요청은 생략
- 성공 시 `eventBus.Publish(response.Data)` 항상 호출 (Store 구독용)
- `HandleError`는 공용 - 요청별 에러 처리 불필요

### Step 2 (필요 시): NetworkConfig.cs에 라우트 추가

```csharp
public static class Routes
{
    // 새 라우트 상수 추가
    public const string NewRoute = "/secure/newRoute";
}
```

### Step 3 (필요 시): Store 구독 추가

Store에서 이 응답 데이터를 저장해야 할 경우:

```csharp
// Store의 Awake()에서
ClientNetwork.Instance.On<L2C.ResponseType>(HandleResponse);

private void HandleResponse(L2C.ResponseType data)
{
    // 데이터 저장
}

// Store의 OnDestroy()에서
ClientNetwork.Instance.Off<L2C.ResponseType>(HandleResponse);
```

## 요청 호출 방법

```csharp
// 방법 A: await
var result = await ClientNetwork.Instance.ReqSomething("a", 1);
if (result.IsSuccess) { /* result.Data */ }

// 방법 B: 콜백 (async 불필요)
ClientNetwork.Instance.ReqSomething("a", 1,
    onSuccess: data => { /* data */ },
    onError: error => { /* error.Code */ });
```

## 파일 위치

| 파일 | 역할 |
|------|------|
| `Network/ClientNetwork.cs` | 모든 Req 메서드, 싱글톤, 이벤트 버스 |
| `Network/Core/HttpTransport.cs` | HTTP POST + JSON (수정하지 않음) |
| `Network/Core/NetworkSession.cs` | 세션 상태, 핑 (수정하지 않음) |
| `Network/Core/NetworkConfig.cs` | 서버 주소, 라우트 |
| `Network/Core/NetworkEventBus.cs` | 타입 기반 pub/sub (수정하지 않음) |
| `Network/Store/AccountStore.cs` | 이벤트 버스 기반 로그인 데이터 저장소 |
| `Network/*_gen.cs` | 자동 생성 패킷 (수정하지 않음) |

## 네임스페이스

| 네임스페이스 | 포함 내용 |
|-------------|----------|
| `FS1.Network.C2L` | 클라이언트→로비 요청 패킷 (DevLogin, Ping 등) |
| `FS1.Network.L2C` | 로비→클라이언트 응답 패킷 (Login, Pong 등) |
| `FS1.Network` | 공통 타입 (LoginClient, Error) |
| `FS1.Network.Error` | Proto, EErrorCode, EErrorHandle |
| `FS1.Network.Core` | 프레임워크 내부 (HttpTransport, NetworkSession 등) |
| `FS1.Network.Store` | 데이터 저장소 (AccountStore) |

## Error/네임스페이스 주의사항

`FS1.Network.Error`는 클래스(Co_gen.cs)이면서 동시에 네임스페이스(Error_gen.cs)임. 항상:
- `using FS1.Network.Error;`를 추가하여 Proto, EErrorCode, EErrorHandle 임포트
- 클래스는 비한정 `Error`, 에러 상세 타입은 `Proto` 사용
- `FS1.Network.Error.Proto`는 절대 쓰지 않음 (모호하여 컴파일 오류)
