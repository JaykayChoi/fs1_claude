#if FS1_INCLUDE_LOCALBACKEND && !FS1_STEAM_RELEASE
using System.Collections.Generic;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Errors;

namespace FS1.Backend.Local
{
    // DEV-ONLY procedural passive-bot scaffold for the Friend (친구) graph — the in-memory model that
    // makes the localbackend friend flows (list / recommend / search / visit / help / guestbook)
    // exercisable OFFLINE in the editor / development build. It is gated
    // FS1_INCLUDE_LOCALBACKEND && !FS1_STEAM_RELEASE, so a Steam RELEASE build compiles it OUT
    // entirely and LocalFriendBackend keeps its empty-return graph (friend is an online feature; the
    // release single-player friend list is EMPTY by design).
    //
    // The bots are PASSIVE: they never send friend requests, never write guestbook entries, never
    // help back. All bot state (the generated roster, which bots are friends vs recommend candidates,
    // per-bot intimacy, the blocked set, the daily-help counters) lives in-memory for the session —
    // there is NO SQLite schema for bots (the guestbook table already persists separately and works
    // with a bot owner_user_id).
    //
    // Generation is LAZY (first access) and DETERMINISTIC — a fixed roster derived only from a name
    // table + the bot index, with CMS picks (crew icon / facility / production) chosen by a stable
    // index into the CMS rows. There is NO UnityEngine.Random and no time-seeded randomness, so the
    // roster is reproducible run to run (wall-clock is used only for relative timestamps like
    // last-login / producing-start, which are expected to move with real time, not randomness).
    internal sealed class LocalFriendBotScaffold
    {
        // A single procedural bot friend. Only the fields the Friend graph surfaces are modeled;
        // everything is plain (no Secure*) — bots are a dev convenience, never a cheat-defense
        // surface (a RAM edit of a bot's intimacy is meaningless in single-player).
        internal sealed class Bot
        {
            public long UserId;
            public string Name;
            public int Level;
            public int ProfileImageNo;
            public string Intro;
            public bool Online;
            public long LastLoginUnixSec;
            public int Intimacy;
            public bool IsFriend;
            public bool IsBlocked;
            public List<Facility> Homestead;

            // The bot's homestead land-expansion count — drives the visitor scene's owned-area/map
            // size (go parity: FriendVisit.homestead_expansion_count from users.homestead_expansion_count).
            // Bots place a few facilities near the origin, so the base map (0) contains them; kept as a
            // field for per-bot variation and forward-consistency.
            public int HomesteadExpansionCount;

            // Whether the bot's primary fleet is docked at its homestead — drives the visitor scene's
            // dock ship (go parity: FriendVisit.fleet_docked_at_home, which the go handler computes from
            // the target's FirstFleet position). Passive bots are always "home", so this is set true when
            // the bot is generated: the docked ship is the sensible default AND makes the visitor-scene
            // docked-ship feature testable in the editor.
            public bool FleetDockedAtHome;

            // In-memory daily-help counter for THIS friend edge (the friend_give_daily mirror). The
            // total/day cap is tracked on the scaffold (the friend_daily give_total mirror).
            public int GiveCntToday;
        }

        // A fixed base above any plausible AUTOINCREMENT users.user_id (single-player saves start at
        // 1 and grow slowly), so a bot UserId can never collide with the save user's id.
        private const long BotUserIdBase = 900000L;

        // A small fixed name table — the roster size is the table length (7 bots). Deterministic:
        // the same names in the same order every run.
        private static readonly string[] BotNames =
        {
            "Marco", "Isabella", "Chen", "Amara", "Dmitri", "Priya", "Kwame",
        };

        // The first N bots start as FRIENDS; the rest are recommend/search candidates. A deterministic
        // split so list/recommend both have content on first access.
        private const int InitialFriendCount = 3;

        private readonly ICmsProvider cms;

        // Lazily generated on first access (null until then).
        private List<Bot> bots;

        // The session-wide total-given-today counter (the friend_daily give_total mirror) + the unix
        // day both it and each bot's GiveCntToday were last valid for. A day rollover resets all
        // counters (the localbackend mirror of go's reset-aware daily upsert; wall-clock, by design —
        // LOCALBACKEND.md Layer 1 "expiry = wall-clock").
        private long dailyResetDay;
        private int giveTotalToday;

        public LocalFriendBotScaffold(ICmsProvider cms)
        {
            this.cms = cms;
        }

        // Bots currently marked as friends.
        internal List<Bot> Friends(long nowSec)
        {
            EnsureGenerated(nowSec);
            var result = new List<Bot>();
            foreach (Bot b in bots)
            {
                if (b.IsFriend && !b.IsBlocked)
                {
                    result.Add(b);
                }
            }
            return result;
        }

        // Non-friend, non-blocked bots — the recommend / search candidate pool. `nameFilter` (when
        // non-null/non-empty) keeps only bots whose name contains it, case-insensitive (the search
        // path); pass null for the unfiltered recommend path.
        internal List<Bot> Candidates(long nowSec, string nameFilter)
        {
            EnsureGenerated(nowSec);
            var result = new List<Bot>();
            foreach (Bot b in bots)
            {
                if (b.IsFriend || b.IsBlocked)
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(nameFilter) &&
                    b.Name.IndexOf(nameFilter, System.StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                result.Add(b);
            }
            return result;
        }

        // Finds a bot by UserId, or null when the id is not a bot (e.g. the save user or a bogus id).
        internal Bot Find(long nowSec, long userId)
        {
            EnsureGenerated(nowSec);
            foreach (Bot b in bots)
            {
                if (b.UserId == userId)
                {
                    return b;
                }
            }
            return null;
        }

        // AddRequest → since bots are passive, an add IMMEDIATELY makes the target a friend
        // (simulating instant acceptance). No-op when the id is not a candidate bot.
        internal void MakeFriend(long nowSec, long userId)
        {
            Bot b = Find(nowSec, userId);
            if (b != null && !b.IsBlocked)
            {
                b.IsFriend = true;
            }
        }

        // Delete → drop the friend edge (the bot returns to the candidate pool).
        internal void RemoveFriend(long nowSec, long userId)
        {
            Bot b = Find(nowSec, userId);
            if (b != null)
            {
                b.IsFriend = false;
            }
        }

        // Block → mutually block: the bot leaves the friend set and enters the blocked set.
        internal void Block(long nowSec, long userId)
        {
            Bot b = Find(nowSec, userId);
            if (b != null)
            {
                b.IsBlocked = true;
                b.IsFriend = false;
            }
        }

        // Unblock → lift the block (the bot returns to the candidate pool; not re-friended).
        internal void Unblock(long nowSec, long userId)
        {
            Bot b = Find(nowSec, userId);
            if (b != null)
            {
                b.IsBlocked = false;
            }
        }

        // Checks the per-friend/day + total/day GIVE caps against the in-memory counters WITHOUT
        // mutating them (a pre-grant peek — a capped help must NOT grant a heart). Returns null when
        // the help is allowed, or the matching FriendHelp* reject code when a cap is exceeded — the
        // localbackend mirror of the go handleHelpFacility give-cap gate (both the per-friend and the
        // total cap map to FriendHelpGiveLimit). There is NO receiver-side cap (passive bots never
        // receive) and NO boost (no facility_help_boosts row is written for a bot), so
        // FriendHelpReceiveLimit / FriendHelpBoostFull never apply here. Rolls the daily counters
        // first so a day-boundary crossing lapses stale counts before the check.
        internal EErrorCode? CheckGiveCaps(Bot bot, long nowSec)
        {
            RollDailyCounters(nowSec);

            if (bot.GiveCntToday >= FriendHelpGivePerFriendDaily.Value)
            {
                return EErrorCode.FriendHelpGiveLimit;
            }
            if (giveTotalToday >= FriendHelpGiveTotalDaily.Value)
            {
                return EErrorCode.FriendHelpGiveLimit;
            }
            return null;
        }

        // Records one help AFTER the heart grant committed: increments the per-friend + total daily
        // give counters and raises the bot's intimacy by FriendIntimacyPerHelp. Call only after
        // CheckGiveCaps returned null and the item persist succeeded (so a failed grant never advances
        // a counter or intimacy).
        internal void RecordHelp(Bot bot)
        {
            bot.GiveCntToday++;
            giveTotalToday++;
            bot.Intimacy += FriendIntimacyPerHelp.Value;
        }

        // Builds a fresh Co.FriendSummary from a bot — a NEW instance every call so a published
        // payload the Store caches can never share mutation with the live bot model.
        internal static FriendSummary ToSummary(Bot b)
        {
            return new FriendSummary
            {
                UserId = (UserId)(uint)b.UserId,
                Name = b.Name,
                Level = b.Level,
                ProfileImageNo = b.ProfileImageNo,
                Intro = b.Intro,
                Online = b.Online,
                LastLoginUnixSec = b.LastLoginUnixSec,
                Intimacy = b.Intimacy,
            };
        }

        // Resets the daily counters when the unix day rolls over (the localbackend mirror of go's
        // reset-aware daily upsert — a stored reset day older than today lapses the counters to 0).
        private void RollDailyCounters(long nowSec)
        {
            long today = nowSec / 86400L;
            if (today == dailyResetDay)
            {
                return;
            }
            dailyResetDay = today;
            giveTotalToday = 0;
            EnsureGenerated(nowSec);
            foreach (Bot b in bots)
            {
                b.GiveCntToday = 0;
            }
        }

        private void EnsureGenerated(long nowSec)
        {
            if (bots != null)
            {
                return;
            }

            dailyResetDay = nowSec / 86400L;

            // Deterministic CMS picks: a stable snapshot of the crew / production rows, indexed by the
            // bot index so the same bot always gets the same icon + homestead. No RNG.
            var crewNos = new List<int>();
            foreach (CmsCrewRow row in cms.GetAllCrewRows())
            {
                crewNos.Add(row.No);
            }
            var productions = new List<CmsProductionRow>();
            foreach (CmsProductionRow row in cms.GetAllProductionRows())
            {
                if (row != null && !row.IsInvalid())
                {
                    productions.Add(row);
                }
            }

            bots = new List<Bot>(BotNames.Length);
            for (int i = 0; i < BotNames.Length; i++)
            {
                bots.Add(BuildBot(i, nowSec, crewNos, productions));
            }
        }

        // Builds one deterministic bot. All derived values are pure functions of the index (no RNG),
        // except the relative timestamps which move with real wall-clock (last login N hours ago,
        // producing started 30 min ago) — expected time-relative display data, not randomness.
        private Bot BuildBot(int index, long nowSec, List<int> crewNos, List<CmsProductionRow> productions)
        {
            int profileImageNo = crewNos.Count > 0 ? crewNos[index % crewNos.Count] : 0;
            return new Bot
            {
                UserId = BotUserIdBase + index,
                Name = "Bot" + BotNames[index],
                // A spread of levels near a sensible default, deterministic per index.
                Level = 5 + (index * 3) % 20,
                ProfileImageNo = profileImageNo,
                Intro = "Passive bot friend #" + index,
                // Alternate online/offline deterministically (not every-third so friends+candidates mix).
                Online = (index % 2) == 0,
                LastLoginUnixSec = nowSec - (index + 1) * 3600L,
                Intimacy = 0,
                IsFriend = index < InitialFriendCount,
                IsBlocked = false,
                // Passive bots are always home, so their primary fleet is docked — the nice default that
                // makes the visitor-scene docked ship visible in the editor (go parity flag).
                FleetDockedAtHome = true,
                Homestead = BuildHomestead(index, nowSec, crewNos, productions),
            };
        }

        // A small procedural homestead: two PRODUCING facilities (a valid facility_no from a chosen
        // production row + that production_no + a crew + a producing-start in the near past, so
        // FacilityStore.IsProducing renders them) plus one idle placed facility, so a visit renders
        // something. Facility ids are display-only (bot homesteads are never persisted), so a stable
        // per-(bot,slot) non-zero id is sufficient.
        private List<Facility> BuildHomestead(
            int index, long nowSec, List<int> crewNos, List<CmsProductionRow> productions)
        {
            var facilities = new List<Facility>();
            if (productions.Count == 0)
            {
                return facilities;
            }

            int crewNo = crewNos.Count > 0 ? crewNos[index % crewNos.Count] : 1;
            long producingStart = nowSec - 1800L; // 30 minutes ago — a near-past cycle.

            for (int slot = 0; slot < 2; slot++)
            {
                CmsProductionRow prod = productions[(index + slot) % productions.Count];
                facilities.Add(new Facility
                {
                    Id = (FacilityId)(ulong)(index * 100L + slot + 1),
                    No = (FacilityNo)prod.FacilityNo,
                    State = EFacilityState.Placed,
                    // Distinct, non-overlapping cells inside the expansion-0 owned area (x 90..109,
                    // y 50..69 — TILE_GRID). Without a position every bot facility renders stacked at
                    // cell (0,0). The go path scans real PosX/PosY, so this is the localbackend-only
                    // dev-bot layout; keep the cells inside the expansion-0 fence (this bot ships
                    // HomesteadExpansionCount = 0).
                    PosX = 93 + slot * 8,
                    PosY = 53,
                    ProductionNo = (ProductionNo)prod.No,
                    ProducedProductionNo = (ProductionNo)prod.No,
                    ProducedCount = 0,
                    ProducingStartUnixSec = (I64Id)producingStart,
                    AssignedCrewNo = (CrewNo)crewNo,
                    Opt = "{}",
                    HelpBoostExpireUnixSec = (I64Id)0L,
                });
            }

            // One idle placed facility (no recipe / no crew) so the homestead is not all-producing.
            CmsProductionRow idleProd = productions[index % productions.Count];
            facilities.Add(new Facility
            {
                Id = (FacilityId)(ulong)(index * 100L + 99),
                No = (FacilityNo)idleProd.FacilityNo,
                State = EFacilityState.Placed,
                // A third cell, clear of the two producing facilities and inside the expansion-0
                // owned area (see the producing-slot comment above).
                PosX = 97,
                PosY = 61,
                ProductionNo = (ProductionNo)0,
                ProducedProductionNo = (ProductionNo)0,
                ProducedCount = 0,
                ProducingStartUnixSec = (I64Id)0L,
                AssignedCrewNo = (CrewNo)0,
                Opt = "{}",
                HelpBoostExpireUnixSec = (I64Id)0L,
            });
            return facilities;
        }
    }
}
#endif
