using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.C2L;
using FS1.Network.L2C;
using FS1.Network.Errors;

namespace FS1.Network.Clients
{
    public sealed class LobbyClient : NetworkClientBase, ILobbyClient
    {
        // Server-time clock. Re-seeded on Login and refreshed on every Pong.
        // Owned by ProjectLifetimeScope; LobbyClient is the only writer.
        private readonly IGameClock gameClock;

        public LobbyClient(
            NetworkSession session,
            NetworkEventBus eventBus,
            NetworkConfig config,
            IGameClock gameClock)
            : base(session, eventBus, config)
        {
            this.gameClock = gameClock;
        }

        public async UniTask<NetworkResponse<Login>> ReqDevLogin(
            string account,
            string password,
            Action<Login> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new DevLogin
            {
                Account = account,
                Password = password,
                Client = CreateLoginClient()
            };
            string url = config.ServerAddress + NetworkConfig.Routes.LoginDev;
            // [Idempotent] — server 의 handleDevLogin 가 재호출 안전. 자동
            // re-login 흐름이 transient 5xx 에 견딜 수 있게 SendWithRetry.
            var response = await SendWithRetry<DevLogin, Login>(
                url, packet, withSessionHeaders: false,
                onSuccess: data =>
                {
                    session.StoreLoginData(data);
                    // Seed the server-time diff before any business logic
                    // runs in this session. Subsequent Pongs refresh it.
                    // Guard against a missing ServerUnixSec field — if the server
                    // omits or returns zero (e.g. older lobbyd during a
                    // staged deploy, proxy stripping unknown fields, JSON
                    // default for absent wrapper), skipping the update keeps
                    // GameClock at diff=0 (local time) instead of jumping to
                    // 1970 from a UpdateFromServerSec(0) catastrophe.
                    if (data.ServerUnixSec != null && data.ServerUnixSec.Value > 0)
                    {
                        gameClock.UpdateFromServerSec(data.ServerUnixSec.Value);
                    }
                    onSuccess?.Invoke(data);
                    Debug.Log($"[LobbyClient] Login success: AccountId={data.AccountId}, Nickname={data.Nickname}");
                },
                onError: onError);
            return response;
        }

        public async UniTask<NetworkResponse<Pong>> ReqPing()
        {
            var packet = new C2L.Ping
            {
                CurrentUnixSec = new I64Id((long)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000))
            };
            string url = config.ServerAddress + NetworkConfig.Routes.Ping;
            // [Idempotent] — 5xx transient 시 SendWithRetry 가 jitter+backoff 3회.
            var response = await SendWithRetry<C2L.Ping, Pong>(
                url, packet, withSessionHeaders: true, onSuccess: null, onError: null);
            if (response.IsSuccess)
            {
                // Refresh the server-time diff so long sessions stay
                // resilient to local-clock drift. Skip if the field is
                // missing or zero — see the same guard rationale in
                // ReqDevLogin. Ping cadence is driven by
                // ClientNetworkBootstrap reading GameConfig.pingIntervalSec;
                // NetworkSession.ScheduleNextPing is no longer the timing
                // source and is intentionally not called here.
                if (response.Data.ServerUnixSec != null && response.Data.ServerUnixSec.Value > 0)
                {
                    gameClock.UpdateFromServerSec(response.Data.ServerUnixSec.Value);
                }
            }
            return response;
        }

        public UniTask<NetworkResponse<L2C.ItemStatus>> ReqItemStatus(
            Action<L2C.ItemStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.ItemStatus;
            // [Idempotent] — READ-only.
            return SendWithRetry<C2L.ItemStatus, L2C.ItemStatus>(
                url, new C2L.ItemStatus(), withSessionHeaders: true,
                onSuccess: data => { onSuccess?.Invoke(data); Debug.Log($"[LobbyClient] ItemStatus loaded: {data.Items?.Count ?? 0} items"); },
                onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FacilityStatus>> ReqFacilityStatus(
            Action<L2C.FacilityStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FacilityStatus;
            // [Idempotent] — READ-only.
            return SendWithRetry<C2L.FacilityStatus, L2C.FacilityStatus>(
                url, new C2L.FacilityStatus(), withSessionHeaders: true,
                onSuccess: data => { onSuccess?.Invoke(data); Debug.Log($"[LobbyClient] FacilityStatus loaded: {data.Facilities?.Count ?? 0} facilities"); },
                onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FacilityKeep>> ReqFacilityKeep(
            FacilityId facilityId,
            Action<L2C.FacilityKeep> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FacilityKeep;
            return SendAsync<C2L.FacilityKeep, L2C.FacilityKeep>(
                url, new C2L.FacilityKeep { FacilityId = facilityId }, withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FacilityMove>> ReqFacilityMove(
            FacilityId facilityId, int posX, int posY, int direction,
            Action<L2C.FacilityMove> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FacilityMove;
            return SendAsync<C2L.FacilityMove, L2C.FacilityMove>(
                url, new C2L.FacilityMove { FacilityId = facilityId, PosX = posX, PosY = posY, Direction = direction },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FacilityBuy>> ReqFacilityBuy(
            FacilityNo facilityNo,
            int posX, int posY, int direction, EFacilityState state,
            Action<L2C.FacilityBuy> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FacilityBuy;
            // Buy-place (B2): populate the new placement fields. State is the EFacilityState int
            // (Inventory=0 / Placed=1) the go handler validates and INSERTs the row with.
            return SendAsync<C2L.FacilityBuy, L2C.FacilityBuy>(
                url,
                new C2L.FacilityBuy
                {
                    FacilityNo = facilityNo,
                    PosX = posX,
                    PosY = posY,
                    Direction = direction,
                    State = (int)state,
                },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.TradePortStatus>> ReqTradePortStatus(
            PortNo portNo,
            Action<L2C.TradePortStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.TradePortStatus;
            return SendAsync<C2L.TradePortStatus, L2C.TradePortStatus>(
                url, new C2L.TradePortStatus { PortNo = portNo },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.TradeBuy>> ReqTradeBuy(
            PortNo portNo, GoodsNo goodsNo, int totalPrice, int count,
            Action<L2C.TradeBuy> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.TradeBuy;
            return SendAsync<C2L.TradeBuy, L2C.TradeBuy>(
                url,
                new C2L.TradeBuy { PortNo = portNo, GoodsNo = goodsNo, TotalPrice = totalPrice, Count = count },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.TradeSell>> ReqTradeSell(
            PortNo portNo, GoodsNo goodsNo, int totalPrice, int count,
            Action<L2C.TradeSell> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.TradeSell;
            return SendAsync<C2L.TradeSell, L2C.TradeSell>(
                url,
                new C2L.TradeSell { PortNo = portNo, GoodsNo = goodsNo, TotalPrice = totalPrice, Count = count },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.TownInvest>> ReqTownInvest(
            PortNo portNo, long goldCount,
            Action<L2C.TownInvest> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.TownInvest;
            return SendAsync<C2L.TownInvest, L2C.TownInvest>(
                url,
                new C2L.TownInvest { PortNo = portNo, GoldCount = (I64Id)goldCount },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildCreate>> ReqGuildCreate(
            string name, EGuildJoinPolicy joinPolicy, int emblemNo,
            Action<L2C.GuildCreate> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildCreate;
            return SendAsync<C2L.GuildCreate, L2C.GuildCreate>(
                url, new C2L.GuildCreate { Name = name, JoinPolicy = joinPolicy, EmblemNo = emblemNo },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildJoin>> ReqGuildJoin(
            GuildId guildId, string message,
            Action<L2C.GuildJoin> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildJoin;
            return SendAsync<C2L.GuildJoin, L2C.GuildJoin>(
                url, new C2L.GuildJoin { GuildId = guildId, Message = message },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildApprove>> ReqGuildApprove(
            GuildId guildId, UserId userId,
            Action<L2C.GuildApprove> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildApprove;
            return SendAsync<C2L.GuildApprove, L2C.GuildApprove>(
                url, new C2L.GuildApprove { GuildId = guildId, UserId = userId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildReject>> ReqGuildReject(
            GuildId guildId, UserId userId,
            Action<L2C.GuildReject> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildReject;
            return SendAsync<C2L.GuildReject, L2C.GuildReject>(
                url, new C2L.GuildReject { GuildId = guildId, UserId = userId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildLeave>> ReqGuildLeave(
            Action<L2C.GuildLeave> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildLeave;
            return SendAsync<C2L.GuildLeave, L2C.GuildLeave>(
                url, new C2L.GuildLeave(),
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildKick>> ReqGuildKick(
            UserId userId,
            Action<L2C.GuildKick> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildKick;
            return SendAsync<C2L.GuildKick, L2C.GuildKick>(
                url, new C2L.GuildKick { UserId = userId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildTransferMaster>> ReqGuildTransferMaster(
            UserId userId,
            Action<L2C.GuildTransferMaster> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildTransferMaster;
            return SendAsync<C2L.GuildTransferMaster, L2C.GuildTransferMaster>(
                url, new C2L.GuildTransferMaster { UserId = userId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildAppointVice>> ReqGuildAppointVice(
            UserId userId,
            Action<L2C.GuildAppointVice> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildAppointVice;
            return SendAsync<C2L.GuildAppointVice, L2C.GuildAppointVice>(
                url, new C2L.GuildAppointVice { UserId = userId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildRemoveVice>> ReqGuildRemoveVice(
            UserId userId,
            Action<L2C.GuildRemoveVice> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildRemoveVice;
            return SendAsync<C2L.GuildRemoveVice, L2C.GuildRemoveVice>(
                url, new C2L.GuildRemoveVice { UserId = userId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildDisband>> ReqGuildDisband(
            Action<L2C.GuildDisband> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildDisband;
            return SendAsync<C2L.GuildDisband, L2C.GuildDisband>(
                url, new C2L.GuildDisband(),
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildStatus>> ReqGuildStatus(
            Action<L2C.GuildStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildStatus;
            return SendAsync<C2L.GuildStatus, L2C.GuildStatus>(
                url, new C2L.GuildStatus(),
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildMembers>> ReqGuildMembers(
            GuildId guildId,
            Action<L2C.GuildMembers> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildMembers;
            return SendAsync<C2L.GuildMembers, L2C.GuildMembers>(
                url, new C2L.GuildMembers { GuildId = guildId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildSearch>> ReqGuildSearch(
            string text,
            Action<L2C.GuildSearch> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildSearch;
            return SendAsync<C2L.GuildSearch, L2C.GuildSearch>(
                url, new C2L.GuildSearch { Text = text },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildSetEmblem>> ReqGuildSetEmblem(
            int emblemNo,
            Action<L2C.GuildSetEmblem> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildSetEmblem;
            return SendAsync<C2L.GuildSetEmblem, L2C.GuildSetEmblem>(
                url, new C2L.GuildSetEmblem { EmblemNo = emblemNo },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildSetNotice>> ReqGuildSetNotice(
            string notice,
            Action<L2C.GuildSetNotice> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildSetNotice;
            return SendAsync<C2L.GuildSetNotice, L2C.GuildSetNotice>(
                url, new C2L.GuildSetNotice { Notice = notice },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildApplicants>> ReqGuildApplicants(
            GuildId guildId,
            Action<L2C.GuildApplicants> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildApplicants;
            return SendAsync<C2L.GuildApplicants, L2C.GuildApplicants>(
                url, new C2L.GuildApplicants { GuildId = guildId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildNoticesGet>> ReqGuildNoticesGet(
            Action<L2C.GuildNoticesGet> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildNoticesGet;
            return SendAsync<C2L.GuildNoticesGet, L2C.GuildNoticesGet>(
                url, new C2L.GuildNoticesGet(),
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildNoticesMarkRead>> ReqGuildNoticesMarkRead(
            Action<L2C.GuildNoticesMarkRead> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildNoticesMarkRead;
            return SendAsync<C2L.GuildNoticesMarkRead, L2C.GuildNoticesMarkRead>(
                url, new C2L.GuildNoticesMarkRead(),
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildStorageGet>> ReqGuildStorageGet(
            Action<L2C.GuildStorageGet> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildStorageGet;
            return SendAsync<C2L.GuildStorageGet, L2C.GuildStorageGet>(
                url, new C2L.GuildStorageGet(),
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildStorageDeposit>> ReqGuildStorageDeposit(
            ItemNo itemNo, long amount,
            Action<L2C.GuildStorageDeposit> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildStorageDeposit;
            return SendAsync<C2L.GuildStorageDeposit, L2C.GuildStorageDeposit>(
                url, new C2L.GuildStorageDeposit { ItemNo = itemNo, Amount = amount },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuildStorageWithdraw>> ReqGuildStorageWithdraw(
            ItemNo itemNo, long amount,
            Action<L2C.GuildStorageWithdraw> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuildStorageWithdraw;
            return SendAsync<C2L.GuildStorageWithdraw, L2C.GuildStorageWithdraw>(
                url, new C2L.GuildStorageWithdraw { ItemNo = itemNo, Amount = amount },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FriendRecommend>> ReqFriendRecommend(
            Action<L2C.FriendRecommend> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FriendRecommend;
            return SendAsync<C2L.FriendRecommend, L2C.FriendRecommend>(
                url, new C2L.FriendRecommend(),
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FriendSearch>> ReqFriendSearch(
            string text,
            Action<L2C.FriendSearch> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FriendSearch;
            return SendAsync<C2L.FriendSearch, L2C.FriendSearch>(
                url, new C2L.FriendSearch { Text = text },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FriendList>> ReqFriendList(
            Action<L2C.FriendList> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FriendList;
            return SendAsync<C2L.FriendList, L2C.FriendList>(
                url, new C2L.FriendList(),
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FriendPresence>> ReqFriendPresence(
            Action<L2C.FriendPresence> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FriendPresence;
            return SendAsync<C2L.FriendPresence, L2C.FriendPresence>(
                url, new C2L.FriendPresence(),
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FriendAddRequest>> ReqFriendAddRequest(
            UserId targetUserId,
            Action<L2C.FriendAddRequest> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FriendAddRequest;
            return SendAsync<C2L.FriendAddRequest, L2C.FriendAddRequest>(
                url, new C2L.FriendAddRequest { TargetUserId = targetUserId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FriendRespond>> ReqFriendRespond(
            UserId userId, bool accept,
            Action<L2C.FriendRespond> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FriendRespond;
            return SendAsync<C2L.FriendRespond, L2C.FriendRespond>(
                url, new C2L.FriendRespond { UserId = userId, Accept = accept },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FriendDelete>> ReqFriendDelete(
            UserId userId,
            Action<L2C.FriendDelete> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FriendDelete;
            return SendAsync<C2L.FriendDelete, L2C.FriendDelete>(
                url, new C2L.FriendDelete { UserId = userId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FriendVisit>> ReqFriendVisit(
            UserId userId,
            Action<L2C.FriendVisit> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FriendVisit;
            return SendAsync<C2L.FriendVisit, L2C.FriendVisit>(
                url, new C2L.FriendVisit { UserId = userId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FriendHelpFacility>> ReqFriendHelpFacility(
            UserId friendUserId, FacilityId facilityId,
            Action<L2C.FriendHelpFacility> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FriendHelpFacility;
            return SendAsync<C2L.FriendHelpFacility, L2C.FriendHelpFacility>(
                url, new C2L.FriendHelpFacility { FriendUserId = friendUserId, FacilityId = facilityId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FriendBlock>> ReqFriendBlock(
            UserId userId,
            Action<L2C.FriendBlock> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FriendBlock;
            return SendAsync<C2L.FriendBlock, L2C.FriendBlock>(
                url, new C2L.FriendBlock { UserId = userId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FriendUnblock>> ReqFriendUnblock(
            UserId userId,
            Action<L2C.FriendUnblock> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FriendUnblock;
            return SendAsync<C2L.FriendUnblock, L2C.FriendUnblock>(
                url, new C2L.FriendUnblock { UserId = userId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuestbookWrite>> ReqGuestbookWrite(
            UserId ownerUserId, string text,
            Action<L2C.GuestbookWrite> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuestbookWrite;
            return SendAsync<C2L.GuestbookWrite, L2C.GuestbookWrite>(
                url, new C2L.GuestbookWrite { OwnerUserId = ownerUserId, Text = text },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuestbookDelete>> ReqGuestbookDelete(
            UserId ownerUserId, GuestbookId entryId,
            Action<L2C.GuestbookDelete> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuestbookDelete;
            return SendAsync<C2L.GuestbookDelete, L2C.GuestbookDelete>(
                url, new C2L.GuestbookDelete { OwnerUserId = ownerUserId, EntryId = entryId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.GuestbookList>> ReqGuestbookList(
            UserId ownerUserId,
            Action<L2C.GuestbookList> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.GuestbookList;
            return SendAsync<C2L.GuestbookList, L2C.GuestbookList>(
                url, new C2L.GuestbookList { OwnerUserId = ownerUserId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.ItemLoadCargo>> ReqItemLoadCargo(
            DefaultFleetNo fleetIdx, ItemNo itemNo, int count,
            Action<L2C.ItemLoadCargo> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.ItemLoadCargo;
            // State-mutating (cargo grows, itemstore shrinks) — plain SendAsync, no retry.
            return SendAsync<C2L.ItemLoadCargo, L2C.ItemLoadCargo>(
                url,
                new C2L.ItemLoadCargo { FleetIdx = fleetIdx, ItemNo = itemNo, Count = count },
                withSessionHeaders: true,
                onSuccess: data => { onSuccess?.Invoke(data); },
                onError: onError);
        }

        public UniTask<NetworkResponse<L2C.ItemUnloadCargo>> ReqItemUnloadCargo(
            DefaultFleetNo fleetIdx, ItemNo itemNo, int count,
            Action<L2C.ItemUnloadCargo> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.ItemUnloadCargo;
            // State-mutating (cargo shrinks, itemstore grows) — plain SendAsync, no retry.
            return SendAsync<C2L.ItemUnloadCargo, L2C.ItemUnloadCargo>(
                url,
                new C2L.ItemUnloadCargo { FleetIdx = fleetIdx, ItemNo = itemNo, Count = count },
                withSessionHeaders: true,
                onSuccess: data => { onSuccess?.Invoke(data); },
                onError: onError);
        }

        public UniTask<NetworkResponse<L2C.ItemUnloadAllCargo>> ReqItemUnloadAllCargo(
            DefaultFleetNo fleetIdx,
            Action<L2C.ItemUnloadAllCargo> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.ItemUnloadAllCargo;
            // State-mutating batch ("모두 하역") — plain SendAsync, no retry.
            return SendAsync<C2L.ItemUnloadAllCargo, L2C.ItemUnloadAllCargo>(
                url,
                new C2L.ItemUnloadAllCargo { FleetIdx = fleetIdx },
                withSessionHeaders: true,
                onSuccess: data => { onSuccess?.Invoke(data); },
                onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FacilityLevelUpStorage>> ReqFacilityLevelUpStorage(
            FacilityId facilityId,
            Action<L2C.FacilityLevelUpStorage> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FacilityLevelUpStorage;
            return SendAsync<C2L.FacilityLevelUpStorage, L2C.FacilityLevelUpStorage>(
                url, new C2L.FacilityLevelUpStorage { FacilityId = facilityId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FacilityAssignCrew>> ReqFacilityAssignCrew(
            FacilityId facilityId, CrewNo crewNo,
            Action<L2C.FacilityAssignCrew> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FacilityAssignCrew;
            return SendAsync<C2L.FacilityAssignCrew, L2C.FacilityAssignCrew>(
                url, new C2L.FacilityAssignCrew { FacilityId = facilityId, CrewNo = crewNo },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FacilityChangeProduction>> ReqFacilityChangeProduction(
            FacilityId facilityId, ProductionNo productionNo,
            Action<L2C.FacilityChangeProduction> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FacilityChangeProduction;
            return SendAsync<C2L.FacilityChangeProduction, L2C.FacilityChangeProduction>(
                url,
                new C2L.FacilityChangeProduction { FacilityId = facilityId, ProductionNo = productionNo },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FacilityAddProducedCount>> ReqFacilityAddProducedCount(
            FacilityId facilityId,
            Action<L2C.FacilityAddProducedCount> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FacilityAddProducedCount;
            return SendAsync<C2L.FacilityAddProducedCount, L2C.FacilityAddProducedCount>(
                url, new C2L.FacilityAddProducedCount { FacilityId = facilityId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FacilityGetProducedItems>> ReqFacilityGetProducedItems(
            FacilityId facilityId,
            Action<L2C.FacilityGetProducedItems> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FacilityGetProducedItems;
            return SendAsync<C2L.FacilityGetProducedItems, L2C.FacilityGetProducedItems>(
                url, new C2L.FacilityGetProducedItems { FacilityId = facilityId },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FacilityGetAllProducedItems>> ReqFacilityGetAllProducedItems(
            Action<L2C.FacilityGetAllProducedItems> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FacilityGetAllProducedItems;
            // The request carries NO fields (mirror the go field-less C2L.FacilityGetAllProducedItems).
            return SendAsync<C2L.FacilityGetAllProducedItems, L2C.FacilityGetAllProducedItems>(
                url, new C2L.FacilityGetAllProducedItems(),
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.CrewStatus>> ReqCrewStatus(
            Action<L2C.CrewStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.CrewStatus;
            // [Idempotent] — READ-only.
            return SendWithRetry<C2L.CrewStatus, L2C.CrewStatus>(
                url, new C2L.CrewStatus(), withSessionHeaders: true,
                onSuccess: data => { onSuccess?.Invoke(data); Debug.Log($"[LobbyClient] CrewStatus loaded: {data.Crews?.Count ?? 0} crews"); },
                onError: onError);
        }

        public UniTask<NetworkResponse<L2C.PortStatus>> ReqPortStatus(
            Action<L2C.PortStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.PortStatus;
            // [Idempotent] — READ-only; warms the server port store, empty response.
            return SendWithRetry<C2L.PortStatus, L2C.PortStatus>(
                url, new C2L.PortStatus(), withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.CrewPortStatus>> ReqCrewPortStatus(
            PortNo portNo,
            Action<L2C.CrewPortStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.CrewPortStatus;
            // [Idempotent] — READ-only inn snapshot for one port.
            return SendWithRetry<C2L.CrewPortStatus, L2C.CrewPortStatus>(
                url, new C2L.CrewPortStatus { PortNo = portNo }, withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.CrewHire>> ReqCrewHire(
            PortNo portNo, CrewNo crewNo,
            Action<L2C.CrewHire> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.CrewHire;
            // State-mutating (hire cost spent, crew granted) — NOT retried.
            return SendAsync<C2L.CrewHire, L2C.CrewHire>(
                url, new C2L.CrewHire { PortNo = portNo, CrewNo = crewNo },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FleetStatus>> ReqFleetStatus(
            Action<L2C.FleetStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FleetStatus;
            // [Idempotent] — READ-only.
            return SendWithRetry<C2L.FleetStatus, L2C.FleetStatus>(
                url, new C2L.FleetStatus(), withSessionHeaders: true,
                onSuccess: data => { onSuccess?.Invoke(data); Debug.Log($"[LobbyClient] FleetStatus loaded: {data.Fleets?.Count ?? 0} fleets"); },
                onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FleetTarget>> ReqFleetTarget(
            int targetPosX, int targetPosY,
            Action<L2C.FleetTarget> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.FleetTarget
            {
                FleetIdx = new DefaultFleetNo(Models.FleetStore.FirstFleetIdx),
                TargetPosX = targetPosX,
                TargetPosY = targetPosY,
            };
            string url = config.ServerAddress + NetworkConfig.Routes.FleetTarget;
            return SendAsync<C2L.FleetTarget, L2C.FleetTarget>(
                url, packet, withSessionHeaders: true,
                onSuccess: data => { onSuccess?.Invoke(data); Debug.Log($"[LobbyClient] FleetTarget set: fleet={data.Fleet?.No.Value}"); },
                onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FleetPath>> ReqFleetPath(
            DefaultFleetNo fleetIdx,
            Action<L2C.FleetPath> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.FleetPath { FleetIdx = fleetIdx };
            string url = config.ServerAddress + NetworkConfig.Routes.FleetPath;
            return SendAsync<C2L.FleetPath, L2C.FleetPath>(
                url, packet, withSessionHeaders: true,
                onSuccess: data => { onSuccess?.Invoke(data); },
                onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FleetArrive>> ReqFleetArrive(
            Action<L2C.FleetArrive> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.FleetArrive
            {
                FleetIdx = new DefaultFleetNo(Models.FleetStore.FirstFleetIdx),
            };
            string url = config.ServerAddress + NetworkConfig.Routes.FleetArrive;
            return SendAsync<C2L.FleetArrive, L2C.FleetArrive>(
                url, packet, withSessionHeaders: true,
                onSuccess: data => { onSuccess?.Invoke(data); Debug.Log($"[LobbyClient] FleetArrive ack: fleet={data.Fleet?.No.Value}"); },
                onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FleetAssignCrew>> ReqFleetAssignCrew(
            ShipId shipId, List<CrewNo> crewNos,
            Action<L2C.FleetAssignCrew> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FleetAssignCrew;
            return SendAsync<C2L.FleetAssignCrew, L2C.FleetAssignCrew>(
                url, new C2L.FleetAssignCrew { ShipId = shipId, CrewNos = crewNos },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FleetChangeFleet>> ReqFleetChangeFleet(
            DefaultFleetNo fleetIdx, int formationIdx, ShipId shipId, List<CrewNo> crewNos,
            Action<L2C.FleetChangeFleet> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FleetChangeFleet;
            return SendAsync<C2L.FleetChangeFleet, L2C.FleetChangeFleet>(
                url,
                new C2L.FleetChangeFleet
                {
                    FleetIdx = fleetIdx,
                    FleetFormationIdx = formationIdx,
                    ShipId = shipId,
                    CrewNos = crewNos,
                },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FleetBuildShip>> ReqFleetBuildShip(
            ShipNo shipNo,
            Action<L2C.FleetBuildShip> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FleetBuildShip;
            return SendAsync<C2L.FleetBuildShip, L2C.FleetBuildShip>(
                url, new C2L.FleetBuildShip { ShipNo = shipNo },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.FleetGetShip>> ReqFleetGetShip(
            Action<L2C.FleetGetShip> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.FleetGetShip;
            return SendAsync<C2L.FleetGetShip, L2C.FleetGetShip>(
                url, new C2L.FleetGetShip(),
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.AuctionStatus>> ReqAuctionStatus(
            Action<L2C.AuctionStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.AuctionStatus;
            return SendAsync<C2L.AuctionStatus, L2C.AuctionStatus>(
                url, new C2L.AuctionStatus(),
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.AuctionRegister>> ReqAuctionRegister(
            EAuctionCategory category, ItemNo productNo, ItemId itemId, long price, int count,
            Action<L2C.AuctionRegister> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.AuctionRegister;
            return SendAsync<C2L.AuctionRegister, L2C.AuctionRegister>(
                url, new C2L.AuctionRegister
                {
                    ProductCategory = category,
                    ProductNo = productNo,
                    ItemId = itemId,
                    Price = (I64Id)price,
                    Count = count,
                },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.AuctionQueryProducts>> ReqAuctionQueryProducts(
            EAuctionCategory category, EAuctionSortPolicy sortPolicy, int page,
            IReadOnlyList<ItemNo> productNos = null,
            Action<L2C.AuctionQueryProducts> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.AuctionQueryProducts;
            var packet = new C2L.AuctionQueryProducts
            {
                Category = category,
                SortPolicy = sortPolicy,
                Page = page,
            };
            if (productNos != null && productNos.Count > 0)
            {
                packet.ProductNos = new List<ItemNo>(productNos);
            }
            return SendAsync<C2L.AuctionQueryProducts, L2C.AuctionQueryProducts>(
                url, packet,
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.AuctionQuerySalePrices>> ReqAuctionQuerySalePrices(
            EAuctionCategory category, ItemNo productNo,
            Action<L2C.AuctionQuerySalePrices> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.AuctionQuerySalePrices;
            return SendAsync<C2L.AuctionQuerySalePrices, L2C.AuctionQuerySalePrices>(
                url, new C2L.AuctionQuerySalePrices
                {
                    Category = category,
                    ProductNo = productNo,
                },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.AuctionBuy>> ReqAuctionBuy(
            AuctionProductId id,
            Action<L2C.AuctionBuy> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.AuctionBuy;
            return SendAsync<C2L.AuctionBuy, L2C.AuctionBuy>(
                url, new C2L.AuctionBuy { Id = id },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.AuctionCancel>> ReqAuctionCancel(
            AuctionProductId id,
            Action<L2C.AuctionCancel> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.AuctionCancel;
            return SendAsync<C2L.AuctionCancel, L2C.AuctionCancel>(
                url, new C2L.AuctionCancel { Id = id },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.AuctionReceiveProceeds>> ReqAuctionReceiveProceeds(
            List<AuctionProductId> ids,
            Action<L2C.AuctionReceiveProceeds> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.AuctionReceiveProceeds;
            return SendAsync<C2L.AuctionReceiveProceeds, L2C.AuctionReceiveProceeds>(
                url, new C2L.AuctionReceiveProceeds { Ids = ids },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.AuctionReregister>> ReqAuctionReregister(
            AuctionProductId id, long price,
            Action<L2C.AuctionReregister> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.AuctionReregister;
            return SendAsync<C2L.AuctionReregister, L2C.AuctionReregister>(
                url, new C2L.AuctionReregister { Id = id, Price = (I64Id)price },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.CheatItem>> ReqCheatItem(
            ItemNo no, long amount, int lv = 0,
            Action<L2C.CheatItem> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.CheatItem;
            return SendAsync<C2L.CheatItem, L2C.CheatItem>(
                url, new C2L.CheatItem { No = no, Amount = amount, Lv = lv },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.CheatNewUniqueItem>> ReqCheatNewUniqueItem(
            ItemNo no,
            Action<L2C.CheatNewUniqueItem> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.CheatNewUniqueItem;
            return SendAsync<C2L.CheatNewUniqueItem, L2C.CheatNewUniqueItem>(
                url, new C2L.CheatNewUniqueItem { No = no },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.CheatDelUniqueItem>> ReqCheatDelUniqueItem(
            ItemId id,
            Action<L2C.CheatDelUniqueItem> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.CheatDelUniqueItem;
            return SendAsync<C2L.CheatDelUniqueItem, L2C.CheatDelUniqueItem>(
                url, new C2L.CheatDelUniqueItem { Id = id },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.CheatStorageLevel>> ReqCheatStorageLevel(
            int level,
            Action<L2C.CheatStorageLevel> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.CheatStorageLevel;
            return SendAsync<C2L.CheatStorageLevel, L2C.CheatStorageLevel>(
                url, new C2L.CheatStorageLevel { Level = level },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.CheatFacilityProducingStart>> ReqCheatFacilityProducingStart(
            FacilityId facilityId, int elapsedSec,
            Action<L2C.CheatFacilityProducingStart> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.CheatFacilityProducingStart;
            return SendAsync<C2L.CheatFacilityProducingStart, L2C.CheatFacilityProducingStart>(
                url, new C2L.CheatFacilityProducingStart
                {
                    FacilityId = facilityId,
                    ElapsedSec = elapsedSec,
                },
                withSessionHeaders: true, onSuccess: onSuccess, onError: onError);
        }

        // 클라 로그인 직후 ClientNetworkBootstrap이 1회 호출.
        // URL은 lobbyd /secure/user/registerChat — lobbyd가 내부에서 notifier.RegisterUser RPC로 pushd에 세션을 등록.
        // 성공 시 caller가 IPushClient.StartFetchLoop()를 호출해 long-poll fetch 루프를 시작.
        // 요청/응답 본문 모두 marker (C2L.RegisterChat / L2C.RegisterChat 둘 다 빈 클래스) — 식별 정보는 X-Secret-Session 헤더로 충분.
        public UniTask<NetworkResponse<L2C.RegisterChat>> ReqRegisterChat(
            Action<L2C.RegisterChat> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.RegisterChat;
            return SendAsync<C2L.RegisterChat, L2C.RegisterChat>(
                url, new C2L.RegisterChat(), withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        // --- Mail routes -----------------------------------------------------------

        public UniTask<NetworkResponse<L2C.MailStatus>> ReqMailStatus(
            Action<L2C.MailStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.MailStatus;
            // [Idempotent] — READ-only snapshot of all mails.
            return SendWithRetry<C2L.MailStatus, L2C.MailStatus>(
                url, new C2L.MailStatus(), withSessionHeaders: true,
                onSuccess: data => { onSuccess?.Invoke(data); Debug.Log($"[LobbyClient] MailStatus loaded: {data.Mails?.Count ?? 0} mails"); },
                onError: onError);
        }

        // --- Track routes ----------------------------------------------------------

        public UniTask<NetworkResponse<L2C.TrackStatus>> ReqTrackStatus(
            Action<L2C.TrackStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.TrackStatus;
            // [Idempotent] — READ-only snapshot (main quest + play tracks).
            return SendWithRetry<C2L.TrackStatus, L2C.TrackStatus>(
                url, new C2L.TrackStatus(), withSessionHeaders: true,
                onSuccess: data => { onSuccess?.Invoke(data); },
                onError: onError);
        }

        public UniTask<NetworkResponse<L2C.TrackMainQuestAccept>> ReqTrackMainQuestAccept(
            MainQuestNo mainQuestNo,
            Action<L2C.TrackMainQuestAccept> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.TrackMainQuestAccept;
            // [Idempotent] — server no-ops when already in_progress or mismatched quest no, so retry is safe.
            return SendWithRetry<C2L.TrackMainQuestAccept, L2C.TrackMainQuestAccept>(
                url, new C2L.TrackMainQuestAccept { MainQuestNo = mainQuestNo }, withSessionHeaders: true,
                onSuccess: data => { onSuccess?.Invoke(data); },
                onError: onError);
        }

        public UniTask<NetworkResponse<L2C.TrackMainQuestReward>> ReqTrackMainQuestReward(
            Action<L2C.TrackMainQuestReward> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.TrackMainQuestReward;
            // State-mutating (item grant + quest advance) — plain SendAsync, no retry.
            return SendAsync<C2L.TrackMainQuestReward, L2C.TrackMainQuestReward>(
                url, new C2L.TrackMainQuestReward(), withSessionHeaders: true,
                onSuccess: data => { onSuccess?.Invoke(data); },
                onError: onError);
        }

        public UniTask<NetworkResponse<L2C.TrackMainQuestComplete>> ReqTrackMainQuestComplete(
            MainQuestNo mainQuestNo,
            Action<L2C.TrackMainQuestComplete> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.TrackMainQuestComplete;
            // State-mutating (quest advance, no reward) — plain SendAsync, no retry.
            return SendAsync<C2L.TrackMainQuestComplete, L2C.TrackMainQuestComplete>(
                url, new C2L.TrackMainQuestComplete { MainQuestNo = mainQuestNo }, withSessionHeaders: true,
                onSuccess: data => { onSuccess?.Invoke(data); },
                onError: onError);
        }

        public UniTask<NetworkResponse<L2C.CheatMainQuestGoTo>> ReqCheatMainQuestGoTo(
            MainQuestNo mainQuestNo,
            Action<L2C.CheatMainQuestGoTo> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.CheatMainQuestGoTo;
            // State-mutating cheat — plain SendAsync, no retry.
            return SendAsync<C2L.CheatMainQuestGoTo, L2C.CheatMainQuestGoTo>(
                url, new C2L.CheatMainQuestGoTo { MainQuestNo = mainQuestNo },
                withSessionHeaders: true,
                onSuccess: data => { onSuccess?.Invoke(data); },
                onError: onError);
        }

        public UniTask<NetworkResponse<L2C.MailRead>> ReqMailRead(
            List<MailId> mailIds,
            Action<L2C.MailRead> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.MailRead { MailIds = mailIds };
            string url = config.ServerAddress + NetworkConfig.Routes.MailRead;
            return SendAsync<C2L.MailRead, L2C.MailRead>(
                url, packet, withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.MailReceive>> ReqMailReceive(
            MailId mailId,
            Action<L2C.MailReceive> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.MailReceive { MailId = mailId };
            string url = config.ServerAddress + NetworkConfig.Routes.MailReceive;
            return SendAsync<C2L.MailReceive, L2C.MailReceive>(
                url, packet, withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.MailReceiveAll>> ReqMailReceiveAll(
            Action<L2C.MailReceiveAll> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.MailReceiveAll;
            return SendAsync<C2L.MailReceiveAll, L2C.MailReceiveAll>(
                url, new C2L.MailReceiveAll(), withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.MailDelete>> ReqMailDelete(
            List<MailId> mailIds,
            Action<L2C.MailDelete> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.MailDelete { MailIds = mailIds };
            string url = config.ServerAddress + NetworkConfig.Routes.MailDelete;
            return SendAsync<C2L.MailDelete, L2C.MailDelete>(
                url, packet, withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.PrologueCompleted>> ReqPrologueCompleted(
            Action<L2C.PrologueCompleted> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.ServerAddress + NetworkConfig.Routes.PrologueCompleted;
            return SendAsync<C2L.PrologueCompleted, L2C.PrologueCompleted>(
                url, new C2L.PrologueCompleted(), withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.RegisterNickname>> ReqRegisterNickname(
            string nickname,
            Action<L2C.RegisterNickname> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.RegisterNickname { Nickname = nickname };
            string url = config.ServerAddress + NetworkConfig.Routes.RegisterNickname;
            return SendAsync<C2L.RegisterNickname, L2C.RegisterNickname>(
                url, packet, withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.ExpandTile>> ReqExpandTile(
            Action<L2C.ExpandTile> onSuccess = null,
            Action<Proto> onError = null)
        {
            // 요청 본문이 비어 있어 필드 없는 C2L.ExpandTile 패킷을 그대로 보낸다 (prologueCompleted 와 동일 형태).
            // withSessionHeaders: true — 인증된 요청. 서버가 세션의 저장된 count 로 다음 확장 단계를 검증한다.
            string url = config.ServerAddress + NetworkConfig.Routes.ExpandTile;
            return SendAsync<C2L.ExpandTile, L2C.ExpandTile>(
                url, new C2L.ExpandTile(), withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.ProfileSetImage>> ReqProfileSetImage(
            CrewNo crewNo,
            Action<L2C.ProfileSetImage> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.ProfileSetImage { CrewNo = crewNo };
            string url = config.ServerAddress + NetworkConfig.Routes.ProfileSetImage;
            return SendAsync<C2L.ProfileSetImage, L2C.ProfileSetImage>(
                url, packet, withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.ProfileSetIntro>> ReqProfileSetIntro(
            string intro,
            Action<L2C.ProfileSetIntro> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.ProfileSetIntro { Intro = intro };
            string url = config.ServerAddress + NetworkConfig.Routes.ProfileSetIntro;
            return SendAsync<C2L.ProfileSetIntro, L2C.ProfileSetIntro>(
                url, packet, withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.CheatMail>> ReqCheatMail(
            MailNo cmsId, string title, string body, string attachment, int expirationSec,
            Action<L2C.CheatMail> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.CheatMail
            {
                CmsId = cmsId,
                Title = title,
                Body = body,
                Attachment = attachment,
                ExpirationSec = expirationSec,
            };
            string url = config.ServerAddress + NetworkConfig.Routes.CheatMail;
            return SendAsync<C2L.CheatMail, L2C.CheatMail>(
                url, packet, withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<L2C.CheatMail>> ReqCheatPendingMail(
            MailNo cmsId, string title, string body, string attachment, int expirationSec,
            Action<L2C.CheatMail> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.CheatMail
            {
                CmsId = cmsId,
                Title = title,
                Body = body,
                Attachment = attachment,
                ExpirationSec = expirationSec,
            };
            string url = config.ServerAddress + NetworkConfig.Routes.CheatPendingMail;
            return SendAsync<C2L.CheatMail, L2C.CheatMail>(
                url, packet, withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        private LoginClient CreateLoginClient()
        {
            return new LoginClient
            {
                // Source the protocol versions from the codegen'd constants
                // (C2lProtocol/L2cProtocol.Version, emitted from the descriptor
                // YAML the server also generates from), NOT a hand-maintained
                // config value — otherwise a codegen version bump silently drifts
                // out of sync with the server and login fails ProtocolVersionMismatch.
                C2LVersion = C2L.C2lProtocol.Version,
                L2CVersion = L2C.L2cProtocol.Version,
                DeviceId = GetDeviceUuid(),
                Platform = ClientPlatform.Resolve(),
                AppVersion = Application.version,
                Lang = EClientLanguage.En,
                Region = ""
            };
        }

        private static string GetDeviceUuid()
        {
            const string Key = "DeviceUuid";
            string stored = PlayerPrefs.GetString(Key, "");
            if (!string.IsNullOrEmpty(stored))
            {
                return stored;
            }

            string generated = Guid.NewGuid().ToString();
            PlayerPrefs.SetString(Key, generated);
            PlayerPrefs.Save();
            return generated;
        }
    }
}
