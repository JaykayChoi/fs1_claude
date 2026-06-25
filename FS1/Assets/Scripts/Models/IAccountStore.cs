using FS1.Cms;
using FS1.Network.L2C;

namespace FS1.Models
{
    public interface IAccountStore
    {
        Login LoginData { get; }
        bool IsLoggedIn { get; }
        AccountId AccountId { get; }
        UserId UserId { get; }
        string Nickname { get; }
        int HomesteadExpansionCount { get; }

        // True once the user has watched the prologue cutscene (login packet flag,
        // identical in go-server and Steam localbackend modes). The post-login gating branch
        // (LoginViewModel) reads this to decide whether to play the prologue overlay.
        bool IsPrologueSeen { get; }

        void ClearLoginData();
    }
}
