package chat

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/route/rtutil"
	"fs1/proto/c2p"
	"fs1/proto/co"
	"fs1/proto/p2c"
	"fs1/pushd/hub"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleFetch(c *gin.Context) {
	packet := &c2p.FFetch{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := hub.Default(c)

	zapper.Debug("fetch recv", "ReqTime", packet.ReqTime)

	messages := s.GetMessages(c)

	out := &p2c.FFetch{
		ReqTime: packet.ReqTime,
		Events:  make([]co.FPushdEvent, 0, len(messages)),
	}

	lineCnt := cms.GetAllowedLineCntPerChatCategory()
	for _, msg := range messages {
		if lineCnt[msg.ChatCategory] <= 0 {
			continue
		}
		event := co.FPushdEvent{
			Type: msg.EventType,
			Msg: co.FChatMsg{
				ChanId:             msg.ChanId,
				Payload:            msg.Payload,
				UserId:             msg.UserId,
				UserName:           msg.UserName,
				ChatProfileImageNo: msg.ChatProfileImageNo,
			},
		}
		out.Events = append(out.Events, event)
		lineCnt[msg.ChatCategory]--
	}

	zapper.Debug("fetch return", "ReqTime", packet.ReqTime, "out", out)

	c.JSON(http.StatusOK, out)
}
