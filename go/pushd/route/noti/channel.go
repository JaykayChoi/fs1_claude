package noti

import (
	"fs1/cms"
	"fs1/proto/l2p"
	"fs1/proto/p2l"
	"fs1/pushd/hub"
	"fs1/pushd/route/rtutil"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleCreateChannel(c *gin.Context) {
	packet := &l2p.FCreateChannel{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	ret := hub.AddNewChannel(cms.ChatCategoryTypeGuild, packet.ChanName)

	out := &p2l.FCreateChannel{
		ChatChannel: ret.FChatChannel,
	}
	c.JSON(http.StatusOK, out)
}

func handleDeleteChannel(c *gin.Context) {
	packet := &l2p.FDeleteChannel{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	ok := hub.RemoveChannel(packet.ChanId)
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	out := &p2l.FDeleteChannel{
		ChanId: packet.ChanId,
	}
	c.JSON(http.StatusOK, out)
}

func handleSystemMsg(c *gin.Context) {
	packet := &l2p.FSystemMsg{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	out := &p2l.FSystemMsg{}
	c.JSON(http.StatusOK, out)

	hub.BroadcastSystemMsg(packet.Msg)
}

func handlePersonalMsg(c *gin.Context) {
	packet := &l2p.FPersonalMsg{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	out := &p2l.FPersonalMsg{}
	c.JSON(http.StatusOK, out)

	hub.BroadcastPersonalSystemMsg(packet.UserId, packet.Msg)
}
