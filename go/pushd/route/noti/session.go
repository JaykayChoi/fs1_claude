package noti

import (
	"fs1/cms"
	"fs1/lobbyd/route/rtutil"
	"fs1/proto/l2p"
	"fs1/proto/p2l"
	"fs1/pushd/hub"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleRegister(c *gin.Context) {
	packet := &l2p.FRegisterUser{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	out := &p2l.FRegisterUser{
		UserId:    packet.UserId,
		SessionId: packet.SessionId,
	}

	// 시스템 채팅 채널은 채팅 unlock이 안되도 등록한다
	// FS1: packet.ChatProfileImageNo 인자 제거 (l2p.FRegisterUser에 필드 미정의 + hub 시그니처도 매개변수 제거됨).
	s := hub.RegisterUserIfNotExists(packet.UserId, packet.UserName, packet.SessionId, packet.GuildId)
	addedIntoNewChannel := hub.AddUserIntoSystemChannel(s)

	// 서버/클러스터서버 채널은 언락 후 등록한다 (항상 동시에 존재하거나 아니거나 함)
	regServer := packet.RegServer
	if regServer.ServerId != cms.ServerIdInvalid && regServer.ClusterId != cms.ClusterIdInvalid {
		chatChannels := hub.GetAllChannels()
		// server
		added, err := addUserIntoServerChannel(cms.ChatCategoryTypeServer, regServer.ServerId.String(), chatChannels, s)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeChatRegisterFailed, err)
			return
		}
		addedIntoNewChannel = addedIntoNewChannel || added
		// cluster
		added, err = addUserIntoServerChannel(cms.ChatCategoryTypeCluster, regServer.ClusterId.String(), chatChannels, s)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeChatRegisterFailed, err)
			return
		}
		addedIntoNewChannel = addedIntoNewChannel || added

		// 전체 채팅 등록
		added = hub.AddUserIntoGlobalChannel(s)
		addedIntoNewChannel = addedIntoNewChannel || added
	}

	if packet.GuildId != cms.GuildIdInvalid {
		chatChannels := hub.GetAllChannels()
		added, err := addUserIntoServerChannel(cms.ChatCategoryTypeGuild, packet.GuildId.String(), chatChannels, s)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeChatRegisterFailed, err)
			return
		}
		addedIntoNewChannel = addedIntoNewChannel || added
	}

	// status 이후에 추가된 채널이 있을 경우에만 새로 전송
	if addedIntoNewChannel {
		hub.ReqRefreshChannel(s)
	}

	c.JSON(http.StatusOK, out)
}

func handleUnregister(c *gin.Context) {
	packet := &l2p.FUnregisterUser{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if ok := hub.UnregisterUser(packet.SessionId); !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	out := &p2l.FUnregisterUser{
		SessionId: packet.SessionId,
	}
	c.JSON(http.StatusOK, out)
}

func handleChangeProfile(c *gin.Context) {
	packet := &l2p.FChangeProfile{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// FS1: packet.ChatProfileImageNo 인자 제거 (l2p.FChangeProfile에 필드 미정의 + hub 시그니처도 매개변수 제거됨).
	if ok := hub.ChangeProfile(packet.SessionId, packet.UserId, packet.UserName); !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	out := &p2l.FChangeProfile{
		UserId:    packet.UserId,
		SessionId: packet.SessionId,
	}
	c.JSON(http.StatusOK, out)
}

func handleCheckForbiddenName(c *gin.Context) {
	packet := &l2p.FCheckForbiddenName{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	passed := !hub.ContainsForbiddenText(packet.Nickname)

	out := &p2l.FCheckForbiddenName{
		Passed: passed,
	}
	c.JSON(http.StatusOK, out)
}

func addUserIntoServerChannel(chatCategory cms.EChatCategoryType, idStr string, chatChannels map[string]*hub.FChatChannelEx, s *hub.FPushSession) (bool, error) {
	channelName := chatCategory.String() + "_" + idStr

	var existingChannel *hub.FChatChannelEx

	if chatChannel, ok := chatChannels[channelName]; ok {
		existingChannel = chatChannel
	}

	if existingChannel == nil {
		existingChannel = hub.AddNewChannel(chatCategory, channelName)
	}

	_, added, err := hub.AddUserIntoChannel(existingChannel.ChanId, s)

	return added, err
}
