package noti

import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/route/rtutil"
	"fs1/proto/l2p"
	"fs1/proto/p2l"
	"fs1/pushd/hub"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleJoinGuildChannel(c *gin.Context) {
	packet := &l2p.FJoinGuildChannel{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if packet.UserId.IsInvalid() {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("invalid user id"))
		return
	}

	if packet.GuildId.IsInvalid() {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("invalid guild id"))
		return
	}

	chatChannels := hub.GetAllChannels()
	s := hub.GetSessionByUserId(packet.UserId)
	if s == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("no session exists: %d", packet.UserId))
		return
	}

	added, err := addUserIntoServerChannel(cms.ChatCategoryTypeGuild, packet.GuildId.String(), chatChannels, s)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	if added {
		s.SetGuildId(packet.GuildId)
		hub.ReqRefreshChannel(s)
	}

	out := &p2l.FJoinGuildChannel{
		UserId:  packet.UserId,
		GuildId: packet.GuildId,
	}

	c.JSON(http.StatusOK, out)
}

func handleLeaveGuildChannel(c *gin.Context) {
	packet := &l2p.FLeaveGuildChannel{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if packet.UserId.IsInvalid() {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("invalid user id"))
		return
	}

	if packet.GuildId.IsInvalid() {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("invalid guild id"))
		return
	}

	s := hub.GetSessionByUserId(packet.UserId)
	if s == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("no session exists: %d", packet.UserId))
		return
	}

	if s.GuildId() != packet.GuildId {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("no matching guild id: %d", packet.GuildId))
		return
	}

	s.SetGuildId(0)

	chatChannels := hub.GetAllChannels()
	removeUserFromDynamicBidirectionalChannel(cms.ChatCategoryTypeGuild, packet.GuildId.String(), chatChannels, s)
	hub.ReqRefreshChannel(s)

	out := &p2l.FLeaveGuildChannel{
		UserId:  packet.UserId,
		GuildId: packet.GuildId,
	}

	c.JSON(http.StatusOK, out)
}

func removeUserFromDynamicBidirectionalChannel(chatCategory cms.EChatCategoryType, idStr string, chatChannels map[string]*hub.FChatChannelEx, s *hub.FPushSession) bool {
	channelName := chatCategory.String() + "_" + idStr

	if chatChannel, ok := chatChannels[channelName]; ok {
		hub.RemoveUserFromDynamicBidirectionalChannel(chatChannel.ChanId, s)
		return true
	}

	return false
}
