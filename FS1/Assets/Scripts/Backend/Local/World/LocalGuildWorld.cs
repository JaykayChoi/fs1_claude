#if FS1_INCLUDE_LOCALBACKEND
using System.Globalization;
using FS1.Cms;

namespace FS1.Backend.Local.World
{
    // SERVER-PARITY: go/lobbyd/world/wguild/wguild.go#CalcLevel — change both sides
    // The localbackend `world/wguild` mirror — the pure guild-domain LOGIC the go server's
    // `world/wguild` package owns: the exp->level derivation + per-level cap accessors driven by the
    // GuildLevel CMS, guild-name validation (reusing the nickname length rule), and the small
    // role/permission/cap-check predicates the guild backend shares. Method names map 1:1 to go
    // `wguild` so the localbackend authority greps against the same vocabulary (route -> world -> genv).
    //
    // What stays on the ROUTE (LocalGuildBackend), NOT here — exactly as go keeps id-minting + the tx
    // in route/wdb: the SQLite transaction, the per-backend mutationLock, the LoadedForSaveId freshness
    // guard, and every eventBus.Publish. This world is the pure validate/derive layer the backend calls.
    //
    // NOTE: GenId is NOT parity-mirrored (and lives on the DB, not here) — id generation is
    // runtime-specific (server sqflake via wguild.GenId vs the localbackend per-save MAX+1 in
    // LocalGuildDatabase.GetNextGuildIdAsync), exactly like auction ids. wguild.GenId has no twin here.
    //
    // A DI singleton over ICmsProvider; it holds no state of its own (pure logic over CMS + args).
    public sealed class LocalGuildWorld
    {
        private readonly ICmsProvider cms;

        public LocalGuildWorld(ICmsProvider cms)
        {
            this.cms = cms;
        }

        // Derives a guild's level (== the CMS row No) from its total accumulated exp using the
        // GuildLevel RequiredTotalExp thresholds. Level is DERIVED, never stored. Mirror of go
        // wguild.CalcLevel / calcLevel:
        //   - the level is the row with the GREATEST RequiredTotalExp still <= exp (highest threshold
        //     reached); an exact hit counts as that level (<=).
        //   - exp above the top row clamps at the top level; empty CMS returns the floor of 1.
        // This build has no guild-exp source, so callers pass exp == 0 and always get level 1.
        // SERVER-PARITY: go/lobbyd/world/wguild/wguild.go#CalcLevel — change both sides
        public int CalcLevel(long exp)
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

        // The GuildLevel CMS row for a level (== No), or null if undefined. Caps come from
        // LevelRow(CalcLevel(exp)). Mirror of go wguild.LevelRow.
        public CmsGuildLevelRow LevelRow(int level)
        {
            return cms.GetGuildLevel(level);
        }

        // Member cap for a level (0 if undefined). Nil-safe. Mirror of go wguild.MaxMembers.
        public int MaxMembers(int level)
        {
            CmsGuildLevelRow row = LevelRow(level);
            return row != null ? row.MaxMembers : 0;
        }

        // Vice-officer cap for a level (0 if undefined). Nil-safe. Mirror of go wguild.MaxVices.
        public int MaxVices(int level)
        {
            CmsGuildLevelRow row = LevelRow(level);
            return row != null ? row.MaxVices : 0;
        }

        // Distinct-item-slot cap of the vault for a level (0 if undefined). Nil-safe. Mirror of go
        // wguild.MaxStorageSlots. The storage deposit slot gate uses MaxStorageSlots(CalcLevel(exp)).
        public int MaxStorageSlots(int level)
        {
            CmsGuildLevelRow row = LevelRow(level);
            return row != null ? row.MaxStorageSlots : 0;
        }

        // Validates a guild name, REUSING the nickname length rule: the rune count (text-element
        // count, not UTF-16 char count — matches go's utf8.RuneCountInString) must be in
        // [NicknameMinLength, NicknameMaxLength]. Mirror of go wguild.IsValidGuildName.
        // SERVER-PARITY: go/lobbyd/world/wguild/wguild.go#IsValidGuildName — change both sides
        public bool IsValidGuildName(string name)
        {
            if (name == null)
            {
                return false;
            }
            int runeCount = RuneCount(name);
            return runeCount >= NicknameMinLength.Value && runeCount <= NicknameMaxLength.Value;
        }

        // Max rune length of a guild notice (공지). A plain code const (NOT a CMS value), mirroring go
        // wguild.GuildNoticeMaxLength; the localbackend guilds.notice column is TEXT (VARCHAR(200) on
        // the go side) to match this bound.
        public const int GuildNoticeMaxLength = 200;

        // Validates a guild notice by rune count (an EMPTY/null notice is valid — it clears the
        // notice). Only length is checked here; manager permission is the backend's gate. Mirror of go
        // wguild.IsValidGuildNotice.
        // SERVER-PARITY: go/lobbyd/world/wguild/wguild.go#IsValidGuildNotice — change both sides
        public bool IsValidGuildNotice(string notice)
        {
            if (notice == null)
            {
                return true;
            }
            return RuneCount(notice) <= GuildNoticeMaxLength;
        }

        // Rune (Unicode text-element) count — the C# equivalent of go's utf8.RuneCountInString, so a
        // multi-byte name (한글/emoji) is measured by visible units, not surrogate/UTF-16 char count.
        private static int RuneCount(string s)
        {
            int count = 0;
            var e = StringInfo.GetTextElementEnumerator(s);
            while (e.MoveNext())
            {
                count++;
            }
            return count;
        }

        // Whether a role may perform guild-management actions (approve/reject/kick/set-emblem/
        // storage-admin): Master OR Vice. Mirror of go wguild.IsManager.
        public bool IsManager(EGuildRole role)
        {
            return role == EGuildRole.Master || role == EGuildRole.Vice;
        }

        // Whether a role is the guild Master (transfer/appoint-vice/disband are master-only). Mirror
        // of go wguild.IsMaster.
        public bool IsMaster(EGuildRole role)
        {
            return role == EGuildRole.Master;
        }

        // Whether one more member fits under the current-level member cap. currentCount includes the
        // master. Mirror of go wguild.CanAddMember.
        public bool CanAddMember(int currentCount, int level)
        {
            return currentCount < MaxMembers(level);
        }

        // Whether one more application fits under the flat applicant cap (NOT level-scaled — the
        // GuildMaxApplicants const). Mirror of go wguild.CanAddApplicant.
        public bool CanAddApplicant(int currentCount)
        {
            return currentCount < GuildMaxApplicants.Value;
        }
    }
}
#endif
