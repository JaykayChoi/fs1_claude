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
        void ClearLoginData();
    }
}
