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

func handleChannels(c *gin.Context) {
	packet := &c2p.FChannels{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := hub.Default(c)

	out := &p2c.FChannels{}

	// FS1: p2c.FChannels.Channels 필드 미정의 (ChannelList로 변경). 채널 목록 채우기 비활성화.
	// if packet.All {
	// 	for _, temp := range hub.GetAllChannels() {
	// 		out.Channels = append(out.Channels, temp.FChatChannel)
	// 	}
	// } else {
	// 	out.Channels = s.Store.Channels.ToProto()
	// }
	_ = packet
	_ = s

	c.JSON(http.StatusOK, out)
}
