package chat

import (
	// FS1: cms.GetAllowedLineCntPerChatCategory 미정의로 cms 사용 라인 주석되어 unused.
	// "fs1/cms"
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

	// FS1: cms.GetAllowedLineCntPerChatCategory 미정의로 라인수 제한 비활성화 (모든 메시지 전송).
	// lineCnt := cms.GetAllowedLineCntPerChatCategory()
	for _, msg := range messages {
		// FS1: lineCnt 미정의로 카테고리별 제한 체크 제거.
		// if lineCnt[msg.ChatCategory] <= 0 {
		// 	continue
		// }
		event := co.FPushdEvent{
			Type: msg.EventType,
			Msg: co.FChatMsg{
				ChanId:   msg.ChanId,
				Payload:  msg.Payload,
				UserId:   msg.UserId,
				UserName: msg.UserName,
				// FS1: co.FChatMsg.ChatProfileImageNo + hub.FMessage.ChatProfileImageNo 둘 다 미정의.
				// ChatProfileImageNo: msg.ChatProfileImageNo,
			},
		}
		out.Events = append(out.Events, event)
		// FS1: lineCnt 미정의로 카운트 감소 제거.
		// lineCnt[msg.ChatCategory]--
	}

	zapper.Debug("fetch return", "ReqTime", packet.ReqTime, "out", out)

	c.JSON(http.StatusOK, out)
}
