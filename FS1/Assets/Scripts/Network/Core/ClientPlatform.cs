using UnityEngine;

namespace FS1.Network.Core
{
    // Unity RuntimePlatform → 서버 EClientPlatform enum 문자열 표기 매핑.
    //
    // 서버(lobbyd 로그인 / gatewayd /endpoint/status)는 packet.Platform 을
    // cms.EClientPlatform 으로 파싱하므로, 클라가 보내는 문자열은 그 enum 의 유효
    // 이름(NA / IOS / AOS / Win / Mac / Bot / Editor — go/codegen/schema/enum.yml)과
    // 정확히 일치해야 한다. Application.platform.ToString()(에디터에선 "WindowsEditor")
    // 은 RuntimePlatform 이름이라 enum 에 없어 서버가 400 "EClientPlatform: undefined
    // enum name" 으로 거절한다. 로그인(LobbyClient)과 gateway status(StatusClient)가
    // 동일 매핑을 쓰도록 단일 소유 — 둘이 갈라지면 한쪽만 통과하는 회귀가 난다.
    //
    // Editor 분기는 Application.isEditor 우선 — 에디터에서 Standalone target 으로
    // 빌드 설정해도 실제 실행은 Editor 이므로 Editor 로 보고한다.
    public static class ClientPlatform
    {
        public static string Resolve()
        {
            if (Application.isEditor)
            {
                return "Editor";
            }
            switch (Application.platform)
            {
                case RuntimePlatform.Android:
                    return "AOS";
                case RuntimePlatform.IPhonePlayer:
                    return "IOS";
                case RuntimePlatform.WindowsPlayer:
                    return "Win";
                case RuntimePlatform.OSXPlayer:
                    return "Mac";
                default:
                    return "NA";
            }
        }
    }
}
