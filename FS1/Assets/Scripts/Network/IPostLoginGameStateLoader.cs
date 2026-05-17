using Cysharp.Threading.Tasks;

namespace FS1.Network
{
    // Login 또는 자동 re-login 성공 직후, 플레이어의 게임 상태를 다시 load 하기 위한
    // 공용 service. Phase I 의 자동 re-login 흐름이 LoginViewModel 의 manual login
    // 흐름과 동일한 단계로 게임 상태를 복원하도록 추출 — 양쪽 호출처가 일관.
    //
    // 호출처:
    //   - LoginViewModel.LoginAsync 가 ReqDevLogin 성공 후
    //   - SessionRecoveryManager 가 자동 re-login 성공 후
    //
    // 두 호출처가 같은 service 를 통과해야 자동 복구 후 빈 화면 (Phase I follow-up
    // HIGH #1) 같은 회귀가 발생 안 함.
    public interface IPostLoginGameStateLoader
    {
        UniTask LoadAllAsync();
    }
}
