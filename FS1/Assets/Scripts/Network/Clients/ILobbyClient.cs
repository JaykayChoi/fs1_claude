using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.L2C;
using FS1.Network.Errors;

// Phase I AC #27 — [Idempotent] 마커는 5xx transient failure 에 대해
// SendWithRetry (jitter+backoff 3 retries) 적용 가능한 endpoint 임을 명시.
// 호출부 (LobbyClient.cs) 는 모든 [Idempotent] 메서드에서 SendWithRetry 를 사용한다.
//
// Eligibility 기준 (IdempotentAttribute.cs 의 명세):
//   - READ-only (*/status, */fetch, */get) → safe
//   - 가용성 체크 (uniqueness lookup) — 서버가 마지막 retry 에서만 commit → safe
//   - State-mutating writes (purchase, consume, move, etc.) — NOT eligible

namespace FS1.Network.Clients
{
    public interface ILobbyClient
    {
        NetworkSession Session { get; }
        event Action OnSessionExpired;
        event Action<string> OnNetworkError;
        event Action<Proto> OnServerError;

        void On<T>(Action<T> handler);
        void Off<T>(Action<T> handler);

        // ReqDevLogin — 첫 호출 시 account create + session 발급, 재호출 시
        // 기존 account 반환 + 새 session 발급 (덮어쓰기). server handleDevLogin
        // 가 동일 (account, password) 재호출에 안전. SessionRecoveryManager 의
        // 자동 re-login 의 핵심 호출이라 transient 5xx 에 대한 retry 가 가장
        // 중요한 endpoint.
        [Idempotent]
        UniTask<NetworkResponse<Login>> ReqDevLogin(
            string account,
            string password,
            Action<Login> onSuccess = null,
            Action<Proto> onError = null);

        // ReqPing — 서버 keepalive. state 변경은 SessionUpdatedAt 갱신뿐이라
        // retry 가 동일 결과 (idempotent). client perspective 에서 5xx 잃으면
        // 다음 ping 까지 대기 — retry 로 즉시 회복.
        [Idempotent]
        UniTask<NetworkResponse<Pong>> ReqPing();

        [Idempotent]
        UniTask<NetworkResponse<L2C.ItemStatus>> ReqItemStatus(
            Action<L2C.ItemStatus> onSuccess = null,
            Action<Proto> onError = null);

        [Idempotent]
        UniTask<NetworkResponse<L2C.FacilityStatus>> ReqFacilityStatus(
            Action<L2C.FacilityStatus> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FacilityKeep>> ReqFacilityKeep(
            FacilityId facilityId,
            Action<L2C.FacilityKeep> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FacilityMove>> ReqFacilityMove(
            FacilityId facilityId, int posX, int posY, int direction,
            Action<L2C.FacilityMove> onSuccess = null,
            Action<Proto> onError = null);

        // Buy-place combine (B2): posX/posY/direction/state populate the new C2L.FacilityBuy
        // request fields so one buy can place the facility (State=Placed). Defaults to
        // Inventory/0/0/0 = the legacy buy-to-inventory request.
        UniTask<NetworkResponse<L2C.FacilityBuy>> ReqFacilityBuy(
            FacilityNo facilityNo,
            int posX, int posY, int direction, EFacilityState state,
            Action<L2C.FacilityBuy> onSuccess = null,
            Action<Proto> onError = null);

        // trade/port_status — read-only 시세 fetch for one port. The response carries
        // one Co.PortGoods per tradable goods sold at the port (price/percent/buyable_count);
        // SendAsync publishes L2C.TradePortStatus on NetworkEventBus so TradeStore caches it.
        // Uses plain SendAsync; not yet classified for retry.
        UniTask<NetworkResponse<L2C.TradePortStatus>> ReqTradePortStatus(
            PortNo portNo,
            Action<L2C.TradePortStatus> onSuccess = null,
            Action<Proto> onError = null);

        // trade/buy — purchase `count` of `goodsNo` for `totalPrice` (the TAX-INCLUDED total for the
        // whole quantity, NOT a per-unit price). State-mutating (gold COST → FirstFleet cargo); the
        // server re-validates the total against its GetBuyTotal, distance, market membership, cargo
        // capacity, and gold before committing. The L2C.TradeBuy response carries the updated fleet +
        // the gold ItemDiff (cost) + the per-port TaxPermille.
        UniTask<NetworkResponse<L2C.TradeBuy>> ReqTradeBuy(
            PortNo portNo, GoodsNo goodsNo, int totalPrice, int count,
            Action<L2C.TradeBuy> onSuccess = null,
            Action<Proto> onError = null);

        // trade/sell — sell `count` of `goodsNo` from FirstFleet cargo for `totalPrice` (the
        // TAX-INCLUDED total for the whole quantity — inverse of buy: cargo → gold CREDIT). The server
        // re-validates the total against its GetSellTotal, distance, market membership, and cargo
        // holding before committing. The L2C.TradeSell response carries the updated fleet + the gold
        // ItemDiff (credit) + the per-port TaxPermille.
        UniTask<NetworkResponse<L2C.TradeSell>> ReqTradeSell(
            PortNo portNo, GoodsNo goodsNo, int totalPrice, int count,
            Action<L2C.TradeSell> onSuccess = null,
            Action<Proto> onError = null);

        // town/invest — spend `goldCount` gold at `portNo` (상업 발전/투자): the gold converts to
        // invest points (investValue = goldCount × InvestItemPointValue) that raise the port's shared
        // commerce exp + the player's per-port accumulator. The server re-validates the per-action
        // min/max bound + gold sufficiency and charges `goldCount` AS-IS. The L2C.TownInvest response
        // carries the new commerce (Level/Exp/Accum) + the gold ItemDiff (cost).
        UniTask<NetworkResponse<L2C.TownInvest>> ReqTownInvest(
            PortNo portNo, long goldCount,
            Action<L2C.TownInvest> onSuccess = null,
            Action<Proto> onError = null);

        // Guild (길드) requests — the CRUD lifecycle + emblem + shared storage vault. Surfaced to
        // gameplay only through IGuildBackend (ports-always); RemoteGuildBackend wraps these 1:1.
        UniTask<NetworkResponse<L2C.GuildCreate>> ReqGuildCreate(
            string name, EGuildJoinPolicy joinPolicy, int emblemNo,
            Action<L2C.GuildCreate> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildJoin>> ReqGuildJoin(
            GuildId guildId, string message,
            Action<L2C.GuildJoin> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildApprove>> ReqGuildApprove(
            GuildId guildId, UserId userId,
            Action<L2C.GuildApprove> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildReject>> ReqGuildReject(
            GuildId guildId, UserId userId,
            Action<L2C.GuildReject> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildLeave>> ReqGuildLeave(
            Action<L2C.GuildLeave> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildKick>> ReqGuildKick(
            UserId userId,
            Action<L2C.GuildKick> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildTransferMaster>> ReqGuildTransferMaster(
            UserId userId,
            Action<L2C.GuildTransferMaster> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildAppointVice>> ReqGuildAppointVice(
            UserId userId,
            Action<L2C.GuildAppointVice> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildRemoveVice>> ReqGuildRemoveVice(
            UserId userId,
            Action<L2C.GuildRemoveVice> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildDisband>> ReqGuildDisband(
            Action<L2C.GuildDisband> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildStatus>> ReqGuildStatus(
            Action<L2C.GuildStatus> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildMembers>> ReqGuildMembers(
            GuildId guildId,
            Action<L2C.GuildMembers> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildSearch>> ReqGuildSearch(
            string text,
            Action<L2C.GuildSearch> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildSetEmblem>> ReqGuildSetEmblem(
            int emblemNo,
            Action<L2C.GuildSetEmblem> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildSetNotice>> ReqGuildSetNotice(
            string notice,
            Action<L2C.GuildSetNotice> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildApplicants>> ReqGuildApplicants(
            GuildId guildId,
            Action<L2C.GuildApplicants> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildNoticesGet>> ReqGuildNoticesGet(
            Action<L2C.GuildNoticesGet> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildNoticesMarkRead>> ReqGuildNoticesMarkRead(
            Action<L2C.GuildNoticesMarkRead> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildStorageGet>> ReqGuildStorageGet(
            Action<L2C.GuildStorageGet> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildStorageDeposit>> ReqGuildStorageDeposit(
            ItemNo itemNo, long amount,
            Action<L2C.GuildStorageDeposit> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuildStorageWithdraw>> ReqGuildStorageWithdraw(
            ItemNo itemNo, long amount,
            Action<L2C.GuildStorageWithdraw> onSuccess = null,
            Action<Proto> onError = null);

        // Friend (친구) requests — Phase 1 graph: recommend/search/list/presence reads +
        // addRequest/respond/delete/block/unblock mutations. Surfaced to gameplay only through
        // IFriendBackend (ports-always); RemoteFriendBackend wraps these 1:1.
        UniTask<NetworkResponse<L2C.FriendRecommend>> ReqFriendRecommend(
            Action<L2C.FriendRecommend> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FriendSearch>> ReqFriendSearch(
            string text,
            Action<L2C.FriendSearch> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FriendList>> ReqFriendList(
            Action<L2C.FriendList> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FriendPresence>> ReqFriendPresence(
            Action<L2C.FriendPresence> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FriendAddRequest>> ReqFriendAddRequest(
            UserId targetUserId,
            Action<L2C.FriendAddRequest> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FriendRespond>> ReqFriendRespond(
            UserId userId, bool accept,
            Action<L2C.FriendRespond> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FriendDelete>> ReqFriendDelete(
            UserId userId,
            Action<L2C.FriendDelete> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FriendBlock>> ReqFriendBlock(
            UserId userId,
            Action<L2C.FriendBlock> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FriendUnblock>> ReqFriendUnblock(
            UserId userId,
            Action<L2C.FriendUnblock> onSuccess = null,
            Action<Proto> onError = null);

        // friend/visit — Phase 3. A READ-ONLY homestead snapshot (owner summary + facility
        // placement) of any non-blocked same-server user. Surfaced to gameplay only through
        // IFriendBackend; RemoteFriendBackend wraps this 1:1.
        UniTask<NetworkResponse<L2C.FriendVisit>> ReqFriendVisit(
            UserId userId,
            Action<L2C.FriendVisit> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FriendHelpFacility>> ReqFriendHelpFacility(
            UserId friendUserId, FacilityId facilityId,
            Action<L2C.FriendHelpFacility> onSuccess = null,
            Action<Proto> onError = null);

        // Guestbook (방명록) requests — Phase 5, under the friend domain. write/delete mutate an
        // owner's book (a most-recent-N ring buffer), list reads it newest-first. Surfaced to
        // gameplay only through IFriendBackend; RemoteFriendBackend wraps these 1:1.
        UniTask<NetworkResponse<L2C.GuestbookWrite>> ReqGuestbookWrite(
            UserId ownerUserId, string text,
            Action<L2C.GuestbookWrite> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuestbookDelete>> ReqGuestbookDelete(
            UserId ownerUserId, GuestbookId entryId,
            Action<L2C.GuestbookDelete> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.GuestbookList>> ReqGuestbookList(
            UserId ownerUserId,
            Action<L2C.GuestbookList> onSuccess = null,
            Action<Proto> onError = null);

        // item/loadCargo — move `count` of `itemNo` (goods only) from the itemstore into
        // the fleet's cargo hold. Response carries the updated Fleet + a consume ItemDiff.
        // State-mutating (cargo grows, itemstore shrinks) — NOT eligible for SendWithRetry.
        UniTask<NetworkResponse<L2C.ItemLoadCargo>> ReqItemLoadCargo(
            DefaultFleetNo fleetIdx, ItemNo itemNo, int count,
            Action<L2C.ItemLoadCargo> onSuccess = null,
            Action<Proto> onError = null);

        // item/unloadCargo — move `count` of `itemNo` from the fleet's cargo hold back into
        // the itemstore. Response carries the updated Fleet + a grant ItemDiff (+ TrackDiff
        // when GetItem accumulation changed). State-mutating — NOT eligible for SendWithRetry.
        UniTask<NetworkResponse<L2C.ItemUnloadCargo>> ReqItemUnloadCargo(
            DefaultFleetNo fleetIdx, ItemNo itemNo, int count,
            Action<L2C.ItemUnloadCargo> onSuccess = null,
            Action<Proto> onError = null);

        // item/unloadAllCargo — move the ENTIRE cargo hold back into the itemstore in one
        // atomic batch ("모두 하역"). Response carries the (emptied) Fleet + the merged grant
        // ItemDiff (+ TrackDiff when changed). State-mutating — NOT eligible for SendWithRetry.
        UniTask<NetworkResponse<L2C.ItemUnloadAllCargo>> ReqItemUnloadAllCargo(
            DefaultFleetNo fleetIdx,
            Action<L2C.ItemUnloadAllCargo> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FacilityLevelUpStorage>> ReqFacilityLevelUpStorage(
            FacilityId facilityId,
            Action<L2C.FacilityLevelUpStorage> onSuccess = null,
            Action<Proto> onError = null);

        // facility/assignCrew — declarative last-write-wins: crewNo != 0 assigns that
        // crew to the facility (auto-moving it off another facility, auto-unassigning
        // the target's previous crew); crewNo == 0 unassigns the facility's current
        // crew. Response carries EVERY affected facility + crew. State-mutating —
        // NOT eligible for SendWithRetry.
        UniTask<NetworkResponse<L2C.FacilityAssignCrew>> ReqFacilityAssignCrew(
            FacilityId facilityId, CrewNo crewNo,
            Action<L2C.FacilityAssignCrew> onSuccess = null,
            Action<Proto> onError = null);

        // facility/changeProduction — set the facility's production_no (recipe). Blocks on
        // uncollected output / a fully-elapsed cycle, consumes no materials, and stamps the
        // producing clock only when a crew is assigned. State-mutating — NOT [Idempotent].
        UniTask<NetworkResponse<L2C.FacilityChangeProduction>> ReqFacilityChangeProduction(
            FacilityId facilityId, ProductionNo productionNo,
            Action<L2C.FacilityChangeProduction> onSuccess = null,
            Action<Proto> onError = null);

        // facility/addProducedCount — settle elapsed production time into produced_count,
        // consuming the recipe's materials (produced = min(timeCount, materialCount)). The
        // response carries the consumed-material itemdiff. State-mutating — NOT [Idempotent].
        UniTask<NetworkResponse<L2C.FacilityAddProducedCount>> ReqFacilityAddProducedCount(
            FacilityId facilityId,
            Action<L2C.FacilityAddProducedCount> onSuccess = null,
            Action<Proto> onError = null);

        // facility/getProducedItems — grant product_amounts[i] * produced_count per product
        // item then zero produced_count (storage-cap gated, fires the GetItem hook). The
        // response carries the granted-item itemdiff. State-mutating — NOT [Idempotent].
        UniTask<NetworkResponse<L2C.FacilityGetProducedItems>> ReqFacilityGetProducedItems(
            FacilityId facilityId,
            Action<L2C.FacilityGetProducedItems> onSuccess = null,
            Action<Proto> onError = null);

        // facility/getAllProducedItems — the "모두 획득" (harvest-all) batch counterpart: collect
        // EVERY eligible placed facility's settled output in one round trip (storage-cap gated as a
        // Goods-headroom partial fill across the aggregate; fires the GetItem hook ONCE). The
        // request carries NO fields. The response carries the touched facilities + the aggregated
        // granted-item itemdiff. State-mutating — NOT [Idempotent].
        UniTask<NetworkResponse<L2C.FacilityGetAllProducedItems>> ReqFacilityGetAllProducedItems(
            Action<L2C.FacilityGetAllProducedItems> onSuccess = null,
            Action<Proto> onError = null);

        [Idempotent]
        UniTask<NetworkResponse<L2C.CrewStatus>> ReqCrewStatus(
            Action<L2C.CrewStatus> onSuccess = null,
            Action<Proto> onError = null);

        // port/status — boot loader that warms the server's port store (all of the
        // user's ports rows). Empty response; called in the status sweep before track.
        [Idempotent]
        UniTask<NetworkResponse<L2C.PortStatus>> ReqPortStatus(
            Action<L2C.PortStatus> onSuccess = null,
            Action<Proto> onError = null);

        // crew/port_status — read-only inn snapshot for one port: the hireable crews
        // (co.CrewUnhired) + inn_updated_sec (unix seconds the client checks for expiry).
        [Idempotent]
        UniTask<NetworkResponse<L2C.CrewPortStatus>> ReqCrewPortStatus(
            PortNo portNo,
            Action<L2C.CrewPortStatus> onSuccess = null,
            Action<Proto> onError = null);

        // crew/hire — purchase one crew from the port's inn. State-mutating: the server
        // validates inn membership + non-expiry, consumes the hire cost, and grants the
        // crew. The L2C.CrewHire response carries item_diff (cost) + the granted crew;
        // the crew auto-publishes as a CrewHire event (NetworkClientBase) → CrewStore.
        UniTask<NetworkResponse<L2C.CrewHire>> ReqCrewHire(
            PortNo portNo, CrewNo crewNo,
            Action<L2C.CrewHire> onSuccess = null,
            Action<Proto> onError = null);

        [Idempotent]
        UniTask<NetworkResponse<L2C.FleetStatus>> ReqFleetStatus(
            Action<L2C.FleetStatus> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FleetTarget>> ReqFleetTarget(
            int targetPosX, int targetPosY,
            Action<L2C.FleetTarget> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FleetPath>> ReqFleetPath(
            DefaultFleetNo fleetIdx,
            Action<L2C.FleetPath> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.FleetArrive>> ReqFleetArrive(
            Action<L2C.FleetArrive> onSuccess = null,
            Action<Proto> onError = null);

        // fleet/assignCrew — crewNos is the ship's NEW FULL ROSTER, order preserved
        // ([0] = the captain; the server persists 1-based cabin indexes, cabin 1 =
        // captain). Absent roster members are unassigned; crews on another ship are
        // pulled automatically; an empty list clears the roster. Response carries
        // every affected ship + crew. State-mutating — NOT eligible for SendWithRetry.
        UniTask<NetworkResponse<L2C.FleetAssignCrew>> ReqFleetAssignCrew(
            ShipId shipId, List<CrewNo> crewNos,
            Action<L2C.FleetAssignCrew> onSuccess = null,
            Action<Proto> onError = null);

        // fleet/changeFleet — move a ship between the dock (fleetIdx 0) and a fleet
        // (fleetIdx>=1). Joining a fleet requires crewNos>=1 and assigns that roster
        // atomically with the fleet_idx change (the "fleet_idx>=1 ⇒ >=1 crew" invariant) AND
        // places the ship at formationIdx (the fleet slot NUMBER: 1..10, front slot = 1 — 0 is
        // reserved for the dock); moving to the dock clears the roster (crewNos ignored) and
        // forces formationIdx 0. Response
        // carries the moved ship + every affected crew. State-mutating — NOT eligible for
        // SendWithRetry.
        UniTask<NetworkResponse<L2C.FleetChangeFleet>> ReqFleetChangeFleet(
            DefaultFleetNo fleetIdx, int formationIdx, ShipId shipId, List<CrewNo> crewNos,
            Action<L2C.FleetChangeFleet> onSuccess = null,
            Action<Proto> onError = null);

        // fleet/buildShip — start ONE shipyard build for shipNo. Response carries the updated
        // Shipyard + the deducted materials (ItemDiff). Shipyard load rides FleetStatus.Shipyard.
        UniTask<NetworkResponse<L2C.FleetBuildShip>> ReqFleetBuildShip(
            ShipNo shipNo,
            Action<L2C.FleetBuildShip> onSuccess = null,
            Action<Proto> onError = null);

        // fleet/getShip — collect the finished build (empty request). Response carries the new Ship
        // + the updated Shipyard.
        UniTask<NetworkResponse<L2C.FleetGetShip>> ReqFleetGetShip(
            Action<L2C.FleetGetShip> onSuccess = null,
            Action<Proto> onError = null);

        // auction/status — load MY marketplace board (LISTED/SOLD + recent DONE history).
        UniTask<NetworkResponse<L2C.AuctionStatus>> ReqAuctionStatus(
            Action<L2C.AuctionStatus> onSuccess = null,
            Action<Proto> onError = null);

        // auction/register — list a product (stackable: productNo+count, itemId 0; unique:
        // itemId, productNo 0, count 1). price = the listing TOTAL in Gold.
        UniTask<NetworkResponse<L2C.AuctionRegister>> ReqAuctionRegister(
            EAuctionCategory category, ItemNo productNo, ItemId itemId, long price, int count,
            Action<L2C.AuctionRegister> onSuccess = null,
            Action<Proto> onError = null);

        // auction/queryProducts — browse the board (category + sort policy + 1-based page +
        // optional product_nos name-search filter; null/empty = unfiltered).
        UniTask<NetworkResponse<L2C.AuctionQueryProducts>> ReqAuctionQueryProducts(
            EAuctionCategory category, EAuctionSortPolicy sortPolicy, int page,
            IReadOnlyList<ItemNo> productNos = null,
            Action<L2C.AuctionQueryProducts> onSuccess = null,
            Action<Proto> onError = null);

        // auction/querySalePrices — per-unit transaction price stats window for one product.
        UniTask<NetworkResponse<L2C.AuctionQuerySalePrices>> ReqAuctionQuerySalePrices(
            EAuctionCategory category, ItemNo productNo,
            Action<L2C.AuctionQuerySalePrices> onSuccess = null,
            Action<Proto> onError = null);

        // auction/buy — pay the price in Gold; the product arrives as a delivery mail.
        UniTask<NetworkResponse<L2C.AuctionBuy>> ReqAuctionBuy(
            AuctionProductId id,
            Action<L2C.AuctionBuy> onSuccess = null,
            Action<Proto> onError = null);

        // auction/cancel — retrieve my LISTED listing; the escrow returns via mail.
        UniTask<NetworkResponse<L2C.AuctionCancel>> ReqAuctionCancel(
            AuctionProductId id,
            Action<L2C.AuctionCancel> onSuccess = null,
            Action<Proto> onError = null);

        // auction/receiveProceeds — settle my SOLD listings (Gold credit, SOLD→DONE).
        UniTask<NetworkResponse<L2C.AuctionReceiveProceeds>> ReqAuctionReceiveProceeds(
            List<AuctionProductId> ids,
            Action<L2C.AuctionReceiveProceeds> onSuccess = null,
            Action<Proto> onError = null);

        // auction/reregister — relist my EXPIRED listing with a new price (fee charged again).
        UniTask<NetworkResponse<L2C.AuctionReregister>> ReqAuctionReregister(
            AuctionProductId id, long price,
            Action<L2C.AuctionReregister> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.CheatItem>> ReqCheatItem(
            ItemNo no, long amount, int lv = 0,
            Action<L2C.CheatItem> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.CheatNewUniqueItem>> ReqCheatNewUniqueItem(
            ItemNo no,
            Action<L2C.CheatNewUniqueItem> onSuccess = null,
            Action<Proto> onError = null);

        // Cheat — delete a single unique item instance by its item_id (dev only;
        // server route is gconf.CheatEnabled-gated). State-mutating.
        UniTask<NetworkResponse<L2C.CheatDelUniqueItem>> ReqCheatDelUniqueItem(
            ItemId id,
            Action<L2C.CheatDelUniqueItem> onSuccess = null,
            Action<Proto> onError = null);

        // Cheat — force-set the user's storage facility to the given level (dev only;
        // server route is gconf.CheatEnabled-gated). State-mutating.
        UniTask<NetworkResponse<L2C.CheatStorageLevel>> ReqCheatStorageLevel(
            int level,
            Action<L2C.CheatStorageLevel> onSuccess = null,
            Action<Proto> onError = null);

        // Cheat — backdate a producing facility's producing_start_unix_sec by elapsedSec so that
        // much production time appears already elapsed (dev only; server route is
        // gconf.CheatEnabled-gated). The enabler for localbackend/online addProducedCount &
        // getProducedItems testing without real-time waiting. State-mutating.
        UniTask<NetworkResponse<L2C.CheatFacilityProducingStart>> ReqCheatFacilityProducingStart(
            FacilityId facilityId, int elapsedSec,
            Action<L2C.CheatFacilityProducingStart> onSuccess = null,
            Action<Proto> onError = null);

        // 클라 로그인 직후 1회 호출. lobbyd가 notifier.RegisterUser RPC로 pushd에 세션을 등록한다.
        // URL은 lobbyd /secure/user/registerChat (NetworkConfig.Routes.RegisterChat) — pushd 직통 아님.
        // 응답 본문은 PushdUrl 만 (L2C.RegisterChat).
        // 성공 시 caller(ClientNetworkBootstrap)가 PushClient.StartFetchLoop()를 호출.
        //
        // **NOT [Idempotent]** — handleRegisterChat 의 G2 compensation rollback 패턴 (RPC 성공 후
        // DB write 실패 시 UnregisterUserDirect) 가 단일 호출 단위로만 안전. client 측 retry 가
        // mid-rollback 상태와 race 하면 orphan pushd session 가능. retry 정책은 서버 측 idempotency
        // 가 강화될 때까지 미적용.
        UniTask<NetworkResponse<L2C.RegisterChat>> ReqRegisterChat(
            Action<L2C.RegisterChat> onSuccess = null,
            Action<Proto> onError = null);

        // Mail — status fetch is [Idempotent] (READ-only). Read/Receive/ReceiveAll/Delete
        // are state-mutating and NOT eligible for SendWithRetry.

        [Idempotent]
        UniTask<NetworkResponse<L2C.MailStatus>> ReqMailStatus(
            Action<L2C.MailStatus> onSuccess = null,
            Action<Proto> onError = null);

        // Track — status fetch (READ-only snapshot: main quest + play tracks +
        // daily reset timer).
        [Idempotent]
        UniTask<NetworkResponse<L2C.TrackStatus>> ReqTrackStatus(
            Action<L2C.TrackStatus> onSuccess = null,
            Action<Proto> onError = null);

        // Track — main quest accept: ready (start dialogue unseen) → in_progress.
        // Server is idempotent (already in_progress → no-op success), so retry is
        // safe. Surfaced to gameplay through ITrackBackend (ports-always).
        [Idempotent]
        UniTask<NetworkResponse<L2C.TrackMainQuestAccept>> ReqTrackMainQuestAccept(
            MainQuestNo mainQuestNo,
            Action<L2C.TrackMainQuestAccept> onSuccess = null,
            Action<Proto> onError = null);

        // Track — main quest reward claim. State-mutating (grants reward items +
        // advances the quest) — NOT eligible for SendWithRetry. Surfaced to gameplay
        // through ITrackBackend (ports-always).
        UniTask<NetworkResponse<L2C.TrackMainQuestReward>> ReqTrackMainQuestReward(
            Action<L2C.TrackMainQuestReward> onSuccess = null,
            Action<Proto> onError = null);

        // Track — main quest complete (auto-finish): advances the quest with NO reward (the
        // reward-step replacement for IsAutoFinishOnComplete quests). State-mutating (quest
        // advance) — NOT eligible for SendWithRetry (a retry after success would hit the next
        // quest). mainQuestNo lets the server reject a stale/mismatched quest as an idempotent
        // no-op. Surfaced through ITrackBackend (ports-always).
        UniTask<NetworkResponse<L2C.TrackMainQuestComplete>> ReqTrackMainQuestComplete(
            MainQuestNo mainQuestNo,
            Action<L2C.TrackMainQuestComplete> onSuccess = null,
            Action<Proto> onError = null);

        // Cheat — jump to the given main quest in un-rewarded state (dev only;
        // server route is gconf.CheatEnabled-gated). State-mutating.
        UniTask<NetworkResponse<L2C.CheatMainQuestGoTo>> ReqCheatMainQuestGoTo(
            MainQuestNo mainQuestNo,
            Action<L2C.CheatMainQuestGoTo> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.MailRead>> ReqMailRead(
            List<MailId> mailIds,
            Action<L2C.MailRead> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.MailReceive>> ReqMailReceive(
            MailId mailId,
            Action<L2C.MailReceive> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.MailReceiveAll>> ReqMailReceiveAll(
            Action<L2C.MailReceiveAll> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.MailDelete>> ReqMailDelete(
            List<MailId> mailIds,
            Action<L2C.MailDelete> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.PrologueCompleted>> ReqPrologueCompleted(
            Action<L2C.PrologueCompleted> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.RegisterNickname>> ReqRegisterNickname(
            string nickname,
            Action<L2C.RegisterNickname> onSuccess = null,
            Action<Proto> onError = null);

        // 공관(Gover) 영토 확장 요청. 요청 본문이 없어 데이터 파라미터를 받지 않는다 —
        // 서버가 저장된 count 로 다음 확장 단계를 재도출한다. 응답의 NewHomesteadExpansionCount
        // 로 확장 후 count 를, ItemDiff(음수 델타)로 차감된 비용 아이템을 전달한다.
        UniTask<NetworkResponse<L2C.ExpandTile>> ReqExpandTile(
            Action<L2C.ExpandTile> onSuccess = null,
            Action<Proto> onError = null);

        // profile/setImage — set the profile image to an OWNED crew's icon (crewNo). The server
        // validates ownership and responds with L2C.ProfileSetImage { ImageNo }. State-mutating —
        // NOT eligible for SendWithRetry. Surfaced to gameplay through IUserBackend (ports-always).
        UniTask<NetworkResponse<L2C.ProfileSetImage>> ReqProfileSetImage(
            CrewNo crewNo,
            Action<L2C.ProfileSetImage> onSuccess = null,
            Action<Proto> onError = null);

        // profile/setIntro — set the one-line intro (자기소개). The server validates rune length
        // (<= ProfileIntroMaxLength) + forbidden words and responds with L2C.ProfileSetIntro
        // { Intro }. Empty intro clears it. State-mutating — NOT eligible for SendWithRetry.
        // Surfaced to gameplay through IUserBackend (ports-always).
        UniTask<NetworkResponse<L2C.ProfileSetIntro>> ReqProfileSetIntro(
            string intro,
            Action<L2C.ProfileSetIntro> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.CheatMail>> ReqCheatMail(
            MailNo cmsId, string title, string body, string attachment, int expirationSec,
            Action<L2C.CheatMail> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<L2C.CheatMail>> ReqCheatPendingMail(
            MailNo cmsId, string title, string body, string attachment, int expirationSec,
            Action<L2C.CheatMail> onSuccess = null,
            Action<Proto> onError = null);
    }
}
