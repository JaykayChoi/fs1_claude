package chat

import (
	"fs1/lobbyd/route/rtutil"
	"fs1/proto/c2p"
	"fs1/proto/p2c"
	"fs1/pushd/hub"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleChannels — 클라가 /chat/channels POST 로 채널 목록을 요청.
//
// packet.All:
//   true  → hub.GetAllChannels() (서버 전체 동적 채널 + cached map).
//   false → 현재 user 가 가입된 채널만 (s.Store.Channels.ToProto()).
//
// 응답: p2c.FChannels.ChannelList ([]co.FChatChannel).
// 레거시 필드 이름은 Channels 였으나 FS1 proto 에서 ChannelList 로 rename.
func handleChannels(c *gin.Context) {
	packet := &c2p.FChannels{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := hub.Default(c)

	out := &p2c.FChannels{}

	if packet.All {
		for _, temp := range hub.GetAllChannels() {
			out.ChannelList = append(out.ChannelList, temp.FChatChannel)
		}
	} else {
		out.ChannelList = s.Store.Channels.ToProto()
	}

	c.JSON(http.StatusOK, out)
}
