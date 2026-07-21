using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;
using CoGuild = FS1.Network.Guild;

namespace FS1.ViewModels.Guild
{
    // Store-less ViewModel for the 길드 가입 안내 popup (GuildJoinPopupView) — the browse/create flow
    // for a player who is NOT in a guild. Owns the guild search list + join + create-with-emblem;
    // this is the slice that used to live on GuildHudViewModel before the no-guild path moved out of
    // the HUD into a PopupView. SF-3: in the localbackend build the search returns empty (the social
    // graph is online-only), so the browse list is empty and the design's empty-state renders; create
    // is fully REAL. No UI Toolkit types leak in; the View subscribes to the plain event signals.
    public sealed class GuildJoinPopupViewModel
    {
        private readonly IGuildBackend guildBackend;
        private readonly ICmsProvider cms;

        private readonly List<CoGuild> browse = new List<CoGuild>();

        public event Action BrowseChanged; // browse list repainted after a search
        public event Action<string> Toast; // transient user feedback

        public GuildJoinPopupViewModel(IGuildBackend guildBackend, ICmsProvider cms)
        {
            this.guildBackend = guildBackend;
            this.cms = cms;
        }

        public IReadOnlyList<CoGuild> Browse => browse;

        // The emblem rows for the create-view picker (No + Image; missing image → FallbackSprite).
        public IEnumerable<CmsGuildEmblemRow> Emblems => cms.GetAllGuildEmblemRows();

        // Level DERIVED from a guild's exp (mirror GuildHudViewModel.CalcGuildLevel): the highest
        // GuildLevel row whose RequiredTotalExp is still <= exp, floor 1.
        public int LevelOf(long exp)
        {
            int level = 1;
            long bestExp = -1;
            foreach (CmsGuildLevelRow row in cms.GetAllGuildLevelRows())
            {
                if (row == null)
                {
                    continue;
                }
                long req = row.RequiredTotalExp;
                if (req <= exp && req > bestExp)
                {
                    bestExp = req;
                    level = row.No;
                }
            }
            return level;
        }

        // Member cap for a browse guild at the given level (the "n / cap" the row shows).
        public int MemberCapOf(int level) => cms.GetGuildLevel(level)?.MaxMembers ?? 0;

        // Browse: empty text returns the recommended list; a term filters by name (server-scoped).
        public async UniTask SearchAsync(string text)
        {
            NetworkResponse<GuildSearch> resp = await guildBackend.SearchGuildsAsync(text ?? string.Empty);
            browse.Clear();
            if (resp.IsSuccess && resp.Data?.Guilds != null)
            {
                browse.AddRange(resp.Data.Guilds);
            }
            BrowseChanged?.Invoke();
        }

        // Join / apply to a guild (the server branches on join_policy). No message input in this
        // design → empty message. Returns success so the View can toast + close on a join.
        public async UniTask<bool> JoinAsync(GuildId guildId, bool isAuto)
        {
            NetworkResponse<GuildJoin> resp = await guildBackend.JoinGuildAsync(guildId, string.Empty);
            if (resp.IsSuccess)
            {
                Toast?.Invoke(isAuto
                    ? L("Loc_GuildJoin_Toast_Joined", "길드에 가입했습니다")
                    : L("Loc_GuildJoin_Toast_Applied", "가입 신청을 보냈습니다"));
            }
            return resp.IsSuccess;
        }

        // Create a guild with the chosen emblem (atomic create-with-emblem — the server persists the
        // pick). Returns success so the View can toast + close.
        public async UniTask<bool> CreateGuildAsync(string name, EGuildJoinPolicy policy, int emblemNo)
        {
            NetworkResponse<GuildCreate> resp = await guildBackend.CreateGuildAsync(name, policy, emblemNo);
            if (resp.IsSuccess)
            {
                Toast?.Invoke(L("Loc_GuildJoin_Toast_Created", "길드를 창설했습니다"));
            }
            return resp.IsSuccess;
        }

        // Localized toast text via the CommonUI code-driven message table (LOCALIZATION.md B2);
        // returns the Korean fallback when the key is missing.
        private static string L(string key, string fallback) => CmsLocalization.Get("CommonUI", key, fallback);
    }
}
