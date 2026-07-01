using System;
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

        // Raised whenever HomesteadExpansionCount changes mid-session — i.e. when the
        // L2C.ExpandTile response advances the server-authoritative count after a
        // successful 공관 tile expand. Subscribers (the Homestead owned-area binder) react
        // by refreshing the owned-area bounds so the map advances without a relog. Not a
        // ReactiveProperty by convention (Stores raise plain events for server-state
        // changes; see FacilityStore.FacilityUpdated / ItemStore.ItemsChanged).
        event Action HomesteadExpansionCountChanged;

        // True once the user has watched the prologue cutscene (login packet flag,
        // identical in go-server and Steam localbackend modes). The post-login gating branch
        // (LoginViewModel) reads this to decide whether to play the prologue overlay.
        bool IsPrologueSeen { get; }

        void ClearLoginData();
    }
}
