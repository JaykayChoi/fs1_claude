using System.Collections.Generic;

namespace FS1.Backend.Blocking
{
    /// <summary>
    /// The single central opt-out list for the global server-request input
    /// blocker. The blocker is DEFAULT-ON: every method on a decorated
    /// <c>IXBackend</c> port enrolls through
    /// <c>IServerRequestBlockService.Track(inner, routeLabel)</c> and raises the
    /// block UNLESS its route label appears here.
    ///
    /// Route-label convention (every decorator MUST follow it): "{Domain}.{Method}"
    /// — the short domain name (Facility, Trade, Cargo, Mail, Port, Fleet, Track,
    /// User, Prologue, Cheat) plus the port method name, e.g. "Trade.BuyGoods",
    /// "Fleet.Target". Labels must be UNIQUE and STABLE; a decorator's exempt
    /// method MUST reference the matching constant below so the decorator's label
    /// and this set can never drift apart.
    ///
    /// Only the "label-(b)" exemptions live here — EXEMPT methods that share a
    /// decorated port with blocking methods (so the port is decorated and the
    /// method must be individually opted out). The "label-(a)" exemptions
    /// (Auth's port is simply NOT decorated; transport infra ping/pushd/gateway
    /// and the post-login status sweep never pass through a domain port) are
    /// auto-exempt by construction and are deliberately NOT listed — an entry for
    /// them would be inert. See .omc/plans/server-request-input-blocker.md
    /// "Decorated surface set".
    ///
    /// Rationale for each entry = "reads + background-automatic":
    /// - Trade.GetPortStatus / Port.ReqPortStatus / Port.ReqCrewPortStatus are
    ///   user-gesture READS (market / inn open) — no double-submit harm.
    /// - Mail.RefreshStatus is a background status refresh.
    /// - Fleet.Path / Fleet.Arrive are automatic follow-ups of the Fleet.Target
    ///   gesture (Target itself blocks), not separate player gestures.
    /// </summary>
    public static class ServerRequestExemptions
    {
        public const string TradeGetPortStatus = "Trade.GetPortStatus";
        public const string MailRefreshStatus = "Mail.RefreshStatus";
        public const string PortReqPortStatus = "Port.ReqPortStatus";
        public const string PortReqCrewPortStatus = "Port.ReqCrewPortStatus";
        public const string FleetPath = "Fleet.Path";
        public const string FleetArrive = "Fleet.Arrive";

        // Auction.Status / Auction.QueryProducts / Auction.QuerySalePrices are user-gesture
        // READS (marketplace open / page browse / 시세 lookup) — no double-submit harm, same
        // rationale as Trade.GetPortStatus.
        public const string AuctionStatus = "Auction.Status";
        public const string AuctionQueryProducts = "Auction.QueryProducts";
        public const string AuctionQuerySalePrices = "Auction.QuerySalePrices";

        // Guild.Status / Guild.Members / Guild.Search / Guild.StorageGet are user-gesture READS
        // (guild panel open / member list / directory search / vault open) — no double-submit
        // harm, same rationale as Trade.GetPortStatus. Every mutating guild op blocks.
        public const string GuildStatus = "Guild.Status";
        public const string GuildMembers = "Guild.Members";
        public const string GuildSearch = "Guild.Search";
        public const string GuildApplicants = "Guild.Applicants";
        public const string GuildNoticesGet = "Guild.NoticesGet";
        public const string GuildStorageGet = "Guild.StorageGet";

        // Friend.Recommend / Friend.Search / Friend.List / Friend.Presence are user-gesture READS
        // (friend panel open / suggestion + directory browse / presence refresh) — no double-submit
        // harm, same rationale as Trade.GetPortStatus. Every mutating friend op blocks.
        public const string FriendRecommend = "Friend.Recommend";
        public const string FriendSearch = "Friend.Search";
        public const string FriendList = "Friend.List";
        public const string FriendPresence = "Friend.Presence";

        // Friend.Visit is a user-gesture READ (opening a player's homestead snapshot) — no
        // double-submit harm, same rationale as Trade.GetPortStatus.
        public const string FriendVisit = "Friend.Visit";

        // Guestbook.List is a user-gesture READ (opening a player's 방명록) — no double-submit harm,
        // same rationale as Trade.GetPortStatus. Guestbook.Write / Guestbook.Delete are real
        // single-submit gestures and BLOCK (not listed here).
        public const string GuestbookList = "Guestbook.List";

        private static readonly HashSet<string> ExemptLabels = new()
        {
            TradeGetPortStatus,
            MailRefreshStatus,
            PortReqPortStatus,
            PortReqCrewPortStatus,
            FleetPath,
            FleetArrive,
            AuctionStatus,
            AuctionQueryProducts,
            AuctionQuerySalePrices,
            GuildStatus,
            GuildMembers,
            GuildSearch,
            GuildApplicants,
            GuildNoticesGet,
            GuildStorageGet,
            FriendRecommend,
            FriendSearch,
            FriendList,
            FriendPresence,
            FriendVisit,
            GuestbookList,
        };

        // True when the given route label must NOT raise the input block. The
        // decorator calls this before Track; an exempt method forwards to the
        // inner port directly with no Register/Unregister.
        public static bool IsExempt(string routeLabel)
        {
            return ExemptLabels.Contains(routeLabel);
        }
    }
}
