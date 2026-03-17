package chat

import (
	"encoding/json"
	"errors"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/route/rtutil"
	"fs1/proto/c2p"
	"fs1/proto/p2c"
	"fs1/pushd/hub"
	"fs1/serr"
	"net/http"
	"unicode/utf8"

	"github.com/gin-gonic/gin"
)

const chatMsgLengthMargin = 10

var gErrChannelIsReadOnly = errors.New("channel is read only.")

type FClientMsg struct {
	Msg string `json:"msg"`
}

func handleMsg(c *gin.Context) {
	packet := &c2p.FMsg{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// 안전하게 시스템 채널은 cms table과 무관하게 무조건 읽기 전용으로 해둠
	if hub.IsSystemChannel(packet.ChanId) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrChannelIsReadOnly)
		return
	}

	s := hub.Default(c)

	chatChan := s.Store.Channels[packet.ChanId]
	// 시스템 채널 이외에도 채팅 불가 설정이 활성화된 채널은 쓰기 불가
	if chatChan.ChatCategoryRow.UseNotChat {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrChannelIsReadOnly)
		return
	}

	clientMsg := FClientMsg{}
	if err := json.Unmarshal([]byte(packet.Msg), &clientMsg); err != nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	haystack := clientMsg.Msg

	row := cms.ChatCategory[chatChan.ChatCategoryNo]
	if row == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	if utf8.RuneCountInString(haystack) > int(row.TextLimit)+chatMsgLengthMargin {
		rtutil.JsonSerr(c, serr.CodeChatMsgMaxLength)
		return
	}
	zapper.Info("chat msg", "user", s.UserName(), "msg", packet.Msg)
	msg := hub.ReplaceChatMsg(packet.Msg)
	chatMsg := hub.NewMessage(cms.PushdEventTypeChatMsg, chatChan.ChatCategoryRow.ChatCategoryType, packet.ChanId, msg, s.UserId(), s.UserName(), s.ChatProfileImageNo())

	out := &p2c.FMsg{}
	c.JSON(http.StatusOK, out)

	hub.BroadcastChatMsg(chatMsg)
}
