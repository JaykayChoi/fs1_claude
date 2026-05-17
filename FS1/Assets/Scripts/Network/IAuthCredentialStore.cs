namespace FS1.Network
{
    // Phase I — 자동 re-login 용 credential 저장소.
    //
    // Walking-skeleton 범위: dev login 의 account/password 만. OAuth (Apple/
    // Google) token 저장은 IAuthSession 등 별도 인터페이스로 확장 가능
    // (SESSION_TODO).
    //
    // 저장 위치는 구현체 결정:
    //   - MemoryAuthCredentialStore: process lifetime 만. 앱 재시작 시 잃음.
    //     walking-skeleton + dev convenience.
    //   - 향후 EncryptedPlayerPrefsCredentialStore 또는 platform-native (iOS
    //     Keychain / Android KeyStore) 가 production 용.
    //
    // SessionRecoveryManager 가 OnSessionExpired 시 HasDevCredential 확인 후
    // TryGetDevCredential 로 가져와 ILobbyClient.ReqDevLogin 자동 호출.
    // 실패하면 LoginScene 으로 fallback.
    public interface IAuthCredentialStore
    {
        bool HasDevCredential { get; }
        void SaveDevCredential(string account, string password);
        bool TryGetDevCredential(out string account, out string password);
        void Clear();
    }
}
