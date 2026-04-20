---
name: 클라이언트 네트워크 프레임워크
description: Unity 클라이언트 네트워크 프레임워크 아키텍처 - ClientNetwork, HttpTransport, 세션, lobbyd 통신
type: project
---

# 클라이언트 네트워크 프레임워크

## 클라이언트 네트워크 프레임워크 (2026-03-30)

Unity 클라이언트 네트워크 프레임워크가 FS1/Assets/Scripts/Network/에 구현됨.

**아키텍처:**
- `ClientNetwork` (MonoBehaviour 싱글톤) - 메인 API 클래스, 이전 언리얼 프로젝트의 UJCNet에 대응
- `HttpTransport` (static) - UnityWebRequest + Newtonsoft.Json HTTP POST 레이어
- `NetworkSession` - 세션 상태 (X-Secret-Session 헤더), 핑 스케줄링
- `NetworkConfig` (static) - 서버 주소 (기본 localhost:9001), 프로토콜 버전, 라우트

**통신 패턴:** HTTP POST + JSON (DefaultContractResolver를 통한 PascalCase 필드)
**응답 처리:** Req 메서드는 `Task<NetworkResponse<T>>`를 반환하며 선택적 콜백 파라미터 포함. 응답 수신 방법 3가지:
- await: `var result = await net.ReqDevLogin(account, pw);` — async 컨텍스트에서 사용
- 콜백: `net.ReqDevLogin(account, pw, onSuccess: login => {}, onError: err => {});` — async가 불편한 곳에서 사용 (UI 버튼 핸들러 등)
- Store (이벤트 버스): `ClientNetwork.Instance.On<Login>(handler)` — 영구 데이터 저장용 (예: AccountStore). 성공 응답마다 NetworkEventBus가 자동 발행.
**JSON 직렬화:** Newtonsoft.Json (com.unity.nuget.newtonsoft-json 3.2.1) - 자동 생성된 프로토콜 클래스가 C# 프로퍼티를 사용하므로 필요
**API 가이드:** `FS1/Assets/Scripts/Network/NETWORK_API_GUIDE.md` - 새 요청 추가 템플릿

**이유:** Go 서버 (lobbyd)가 Gin HTTP + JSON을 사용. 이전 언리얼 프로젝트도 UJCNet으로 동일한 패턴 사용. Unity의 단순성을 위해 Store 패턴 대신 이벤트 방식 선택.

**적용 방법:** 새 네트워크 요청은 다음 패턴을 따름: C2L 네임스페이스에서 패킷 생성, HttpTransport.PostAsync 호출, 이벤트로 응답 처리. 향후 서버 (etcd, pushd)도 유사한 패턴 사용 예정.

**네임스페이스 주의사항:** `FS1.Network.Error`는 클래스 (Co_gen.cs)이면서 동시에 네임스페이스 (Error_gen.cs)임. 항상 `using FS1.Network.Error;`를 사용하고 Error 타입은 비한정명으로 참조 (Proto, EErrorCode, EErrorHandle).
