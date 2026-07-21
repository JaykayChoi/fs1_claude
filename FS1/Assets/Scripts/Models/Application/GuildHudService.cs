using System;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Core.Navigation;
using FS1.Factories;
using FS1.Network.Core;
using FS1.Network.L2C;
using FS1.Views.Guild;
using VContainer;

namespace FS1.Models.Application
{
    // The single 길드 button entry point. Open() routes by membership: a player NOT in a guild sees
    // the 길드 가입 안내 PopupView (GuildJoinPopupView); a player IN a guild sees the guild HUD
    // (GuildHudView, the AuctionHudService-twin focused overlay keeping only the Gold currency pill).
    // Membership is decided by a GetGuildStatus pre-check (a read, exempt from the input blocker).
    public interface IGuildHudService
    {
        void Open();
        // Directly open the guild HUD, skipping the membership pre-check — for callers that already
        // know the player just became a member (the join popup after a successful auto-join / create).
        // The HUD self-guards: opened without a guild, its OnGuildChanged closes it again.
        void OpenHud();
        void Close();
    }

    public sealed class GuildHudService : IGuildHudService
    {
        // CommonUI table entry shown as the chrome title while the guild HUD is the top overlay.
        private const string TitleTable = "CommonUI";
        private const string TitleKey = "Loc_Guild_Title";

        private readonly IGuildHudState state;
        private readonly IHudOverlayState overlay;
        private readonly HudManager hudManager;

        // Lazy resolve GuildHudView via IObjectResolver — breaks the View↔Service cycle; the eager
        // Container.Resolve happens in ProjectLifetimeScope.OnSceneLoaded, so by the time OpenHud()
        // runs the View's Awake/Start have completed and root is cached (AuctionHudService rationale).
        private readonly IObjectResolver resolver;

        // Membership check (the no-guild → popup routing) + the no-guild onboarding popup.
        private readonly IGuildBackend guildBackend;
        private readonly PopupFactory<GuildJoinPopupView> joinPopupFactory;

        // Live overlay-stack entry while the HUD is open; nulled on Close so Open/Close can repeat.
        private IDisposable overlayScope;

        public GuildHudService(
            IGuildHudState state,
            IHudOverlayState overlay,
            HudManager hudManager,
            IObjectResolver resolver,
            IGuildBackend guildBackend,
            PopupFactory<GuildJoinPopupView> joinPopupFactory)
        {
            this.state = state;
            this.overlay = overlay;
            this.hudManager = hudManager;
            this.resolver = resolver;
            this.guildBackend = guildBackend;
            this.joinPopupFactory = joinPopupFactory;
        }

        public void Open()
        {
            RouteAsync().Forget();
        }

        // Read the caller's guild status, then route: in a guild → the HUD; otherwise → the popup.
        private async UniTaskVoid RouteAsync()
        {
            NetworkResponse<GuildStatus> status = await guildBackend.GetGuildStatusAsync();
            // co.Guild is a class: the localbackend leaves Guild null with no guild; the remote returns
            // a zero-GuildId Guild. Both "no guild" shapes route to the onboarding popup.
            bool hasGuild = status.IsSuccess && status.Data != null
                && status.Data.Guild != null && status.Data.Guild.GuildId.Value != 0;
            if (hasGuild)
            {
                OpenHud();
            }
            else
            {
                joinPopupFactory.Open();
            }
        }

        public void OpenHud()
        {
            if (state.IsActive.Value)
            {
                return;
            }

            state.SetActive(true);

            // The chrome currency contract keeps just the Gold pill (mirrors the auction overlay:
            // gold + centered title + close X); every other shared chrome region hides while open.
            overlayScope = overlay.PushLocalized(
                TitleTable, TitleKey, Close, HudChromeSet.Gold, showIcon: false);

            hudManager.NavigateTo(resolver.Resolve<GuildHudView>());
        }

        public void Close()
        {
            if (!state.IsActive.Value)
            {
                return;
            }

            state.SetActive(false);
            overlayScope?.Dispose();
            overlayScope = null;
            hudManager.GoBack();
        }
    }
}
