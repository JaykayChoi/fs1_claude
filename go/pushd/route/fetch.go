package route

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

// handleFetch — unified long-poll endpoint for all pushd categories (chat,
// game, control). hub.GetMessages blocks until the session buffer has events
// or the poll interval times out.
//
// Chat-category events are subject to per-ChatCategory line limits
// (cms.GetAllowedLineCntPerChatCategory). Game and control events always
// pass through.
func handleFetch(c *gin.Context) {
	packet := &c2p.FFetch{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := hub.Default(c)

	zapper.Debug("fetch recv", "ReqTime", packet.ReqTime)

	zapper.Info("[DBG-MAIL-7] handleFetch: waiting for messages",
		"UserId", int(s.UserId()), "SessionId", s.Id())

	messages := s.GetMessages(c)

	// Log each message category for debugging.
	for i, msg := range messages {
		zapper.Info("[DBG-MAIL-7] handleFetch: message received",
			"Idx", i, "Category", msg.Category.String(),
			"SubType", msg.SubType, "Payload", msg.Payload,
			"UserId", int(s.UserId()))
	}

	out := &p2c.FFetch{
		ReqTime: packet.ReqTime,
		Events:  make([]co.FPushdEvent, 0, len(messages)),
	}

	lineCnt := cms.GetAllowedLineCntPerChatCategory()
	for _, msg := range messages {
		isChat := msg.Category == cms.PushdCategoryChat
		if isChat && int(msg.ChatCategory) < len(lineCnt) && lineCnt[msg.ChatCategory] <= 0 {
			continue
		}
		event := co.FPushdEvent{
			Category: msg.Category,
			Type:     msg.SubType,
			Msg: co.FPushdMsg{
				ChanId:   msg.ChanId,
				Payload:  msg.Payload,
				UserId:   msg.UserId,
				UserName: msg.UserName,
			},
		}
		out.Events = append(out.Events, event)
		if isChat && int(msg.ChatCategory) < len(lineCnt) {
			lineCnt[msg.ChatCategory]--
		}
	}

	zapper.Debug("fetch return", "ReqTime", packet.ReqTime, "out", out)

	c.JSON(http.StatusOK, out)
}
