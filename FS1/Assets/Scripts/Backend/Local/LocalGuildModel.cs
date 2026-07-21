#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Cms;
using FS1.Core.Base;

namespace FS1.Backend.Local
{
    // One member row of the in-memory guild model (the guild_members mirror). In single-player the
    // members list of the save's own guild holds exactly ONE entry — the save user as Master — but
    // the shape mirrors the go []co.FGuildMember for parity/forward-consistency.
    internal sealed class LocalGuildMemberEntry
    {
        public long MemberUserId;
        public EGuildRole Role;
        public int Level;
        public long Contribution;
        public long JoinedUnixSec;
    }

    // One guild the save knows about (the genv.FGuild + its members + its vault, in one in-memory
    // aggregate). In single-player this is at most the save's OWN guild — the social ops that would
    // add foreign guilds are no-op (SF-3). Cheat-relevant numerics are Secure*-wrapped
    // (STEAM_BUILD_MODE.md Layer 2): Exp (the level driver — a scanner bumping it would raise the
    // storage-slot / member caps) and every vault Amount (a scanner bumping a vault amount would
    // enable a free withdraw). Plain display fields (name, emblem_no, join_policy) need no wrapper.
    internal sealed class LocalGuildEntry
    {
        public long GuildId;
        public int ServerId;
        public long MasterUserId;
        public string Name;
        public EGuildJoinPolicy JoinPolicy;
        public int EmblemNo;
        public long CreatedUnixSec;

        // guilds.notice (공지) — a plain display string (NOT Secure*), edited by the manager via
        // SetNoticeAsync. Empty string = no notice.
        public string Notice;

        // guilds.exp — level is DERIVED from this via LocalGuildWorld.CalcLevel, never stored. This
        // build has no guild-exp source, so it stays 0 (every guild is level 1). SecureLong because
        // it is the cap driver (mirror of genv.FGuild.Exp).
        public SecureLong Exp;

        // The membership list (guild_members). In single-player: one entry, the master.
        public readonly List<LocalGuildMemberEntry> Members = new List<LocalGuildMemberEntry>();

        // The shared vault (guild_items): item_no -> Secure* amount. Distinct-slot count = Count.
        public readonly Dictionary<int, SecureLong> Vault = new Dictionary<int, SecureLong>();
    }

    // The Guild domain's in-memory authoritative model — the localbackend mirror of the go server's
    // genv guild state (LOCALBACKEND.md §3/§4). It holds the save's own guild (if any) as a
    // Secure*-guarded aggregate. Keyed by long guildId so the shape matches the go guilds map, but
    // single-player only ever holds 0..1 entries (the save's own guild); MyGuildId is the
    // users.guild_id pointer mirror (0 = the save is in no guild).
    //
    // Loaded LAZILY from the encrypted SQLite tables on the first StatusAsync (the auction-board
    // pattern — guild is NOT part of the login sweep, since it has no Store to publish at login);
    // every mutation validates against and mutates THIS instance, then persists + publishes. Never
    // `new`d privately — the DI singleton every guild path shares.
    public sealed class LocalGuildModel
    {
        private readonly Dictionary<long, LocalGuildEntry> guilds = new Dictionary<long, LocalGuildEntry>();

        // The save's own guild id (users.guild_id mirror). 0 = the save is in no guild.
        public long MyGuildId { get; private set; }

        // The save id this model was last loaded for — the localbackend freshness stamp
        // (LOCALBACKEND.md G1). Mutations reject InvalidState when it is null (never loaded) or
        // != backend.ActiveSaveId (a singleton left over from a different save). SaveId? so
        // "never loaded" is distinct from a real id.
        public SaveId? LoadedForSaveId { get; private set; }

        // CLEAR-THEN-LOAD the save's guild aggregate from its raw rows. In single-player there is at
        // most one guild row (the save's own), so `guildRows` holds 0..1 rows; members/applicants/
        // items are joined by guild_id into that entry. Stamps the loaded save id for the freshness
        // guard. Every Secure* field is re-wrapped so none is ever left `default`.
        public void LoadFrom(
            IEnumerable<GuildRow> guildRows,
            IEnumerable<GuildMemberRow> memberRows,
            IEnumerable<GuildItemRow> itemRows,
            SaveId loadedForSaveId)
        {
            guilds.Clear();
            MyGuildId = 0;

            if (guildRows != null)
            {
                foreach (GuildRow r in guildRows)
                {
                    var entry = new LocalGuildEntry
                    {
                        GuildId = r.GuildId,
                        ServerId = r.ServerId,
                        MasterUserId = r.MasterUserId,
                        Name = r.Name,
                        JoinPolicy = (EGuildJoinPolicy)r.JoinPolicy,
                        EmblemNo = r.EmblemNo,
                        CreatedUnixSec = r.CreatedUnixSec,
                        Notice = r.Notice ?? string.Empty,
                        Exp = (SecureLong)r.Exp,
                    };
                    guilds[r.GuildId] = entry;
                    // The single loaded guild row IS the save's own guild (the localbackend never
                    // stores a guild the save is not in), so its id is the users.guild_id pointer.
                    MyGuildId = r.GuildId;
                }
            }

            if (memberRows != null)
            {
                foreach (GuildMemberRow m in memberRows)
                {
                    if (guilds.TryGetValue(m.GuildId, out LocalGuildEntry entry))
                    {
                        entry.Members.Add(new LocalGuildMemberEntry
                        {
                            MemberUserId = m.MemberUserId,
                            Role = (EGuildRole)m.Role,
                            Level = m.Level,
                            Contribution = m.Contribution,
                            JoinedUnixSec = m.JoinedUnixSec,
                        });
                    }
                }
            }

            if (itemRows != null)
            {
                foreach (GuildItemRow it in itemRows)
                {
                    if (guilds.TryGetValue(it.GuildId, out LocalGuildEntry entry))
                    {
                        entry.Vault[it.ItemNo] = (SecureLong)it.Amount;
                    }
                }
            }

            LoadedForSaveId = loadedForSaveId;
        }

        // The save's own guild entry, or false if the save is in no guild. The out entry is the live
        // Secure* model entry, never a copy.
        internal bool TryGetMyGuild(out LocalGuildEntry entry)
        {
            entry = null;
            if (MyGuildId == 0)
            {
                return false;
            }
            return guilds.TryGetValue(MyGuildId, out entry);
        }

        // Look up any known guild by id (single-player: only the save's own).
        internal bool TryGetGuild(long guildId, out LocalGuildEntry entry)
        {
            return guilds.TryGetValue(guildId, out entry);
        }

        // Records a newly-created guild on the model (the post-commit half of CreateGuild —
        // mutate-after-commit, so model == DB). The caller passes the fully-built entry (self as the
        // single master member). Sets MyGuildId to the new guild.
        internal void AddGuild(LocalGuildEntry entry)
        {
            guilds[entry.GuildId] = entry;
            MyGuildId = entry.GuildId;
        }

        // Removes the save's own guild from the model (the post-commit half of Leave/Disband) and
        // clears the pointer. Leave keeps the guild alive on the go server, but in single-player the
        // 1-member guild is effectively gone from the save's view either way (Leave is only reachable
        // by a non-master, which a single-player master never is — so this is the disband path in
        // practice; kept general for parity).
        internal void RemoveMyGuild()
        {
            if (MyGuildId != 0)
            {
                guilds.Remove(MyGuildId);
                MyGuildId = 0;
            }
        }
    }
}
#endif
