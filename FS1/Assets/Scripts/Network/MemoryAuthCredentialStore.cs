namespace FS1.Network
{
    // Walking-skeleton 메모리 기반 IAuthCredentialStore. Process lifetime 동안만
    // 유효 — 앱 재시작 시 credential 잃음. 그래서 첫 실행 또는 재시작 직후엔
    // 자동 re-login 불가, 사용자가 LoginScene 에서 manual 입력 → store 채워짐
    // → 그 이후 OnSessionExpired 발생 시점부터 자동 re-login 동작.
    //
    // Production 에서는 EncryptedPlayerPrefs 또는 platform-native secure storage
    // 로 교체 (SESSION_TODO).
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
}
