namespace FS1.Network
{
    // Walking-skeleton 메모리 기반 IAuthCredentialStore. Process lifetime 동안만
    // 유효 — 앱 재시작 시 credential 잃음. 그래서 첫 실행 또는 재시작 직후엔
    // 자동 re-login 불가, 사용자가 LoginScene 에서 manual 입력 → store 채워짐
    // → 그 이후 OnSessionExpired 발생 시점부터 자동 re-login 동작.
    //
    // **production 빌드 금지** — password 를 평문으로 보관해 process dump / heap
    // inspection 으로 추출 가능. `#if UNITY_EDITOR || DEVELOPMENT_BUILD` 가드로
    // release 빌드에서는 컴파일 자체 제외 (code review MEDIUM #5). production 은
    // EncryptedPlayerPrefs 또는 platform-native secure storage 로 교체 (SESSION_TODO).
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public sealed class MemoryAuthCredentialStore : IAuthCredentialStore
    {
        private string devAccount;
        private string devPassword;

        public bool HasDevCredential =>
            !string.IsNullOrEmpty(devAccount) && !string.IsNullOrEmpty(devPassword);

        public void SaveDevCredential(string account, string password)
        {
            devAccount = account;
            devPassword = password;
        }

        public bool TryGetDevCredential(out string account, out string password)
        {
            account = devAccount;
            password = devPassword;
            return HasDevCredential;
        }

        public void Clear()
        {
            devAccount = null;
            devPassword = null;
        }
    }
#endif
}
